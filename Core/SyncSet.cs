using System;
using System.Collections;
using System.Collections.Generic;

namespace Mirror
{
    public class SyncSet<T> : SyncObject, ISet<T>
    {
        public Action<T> OnAdd;

        public Action<T> OnRemove;

        public Action OnClear;

        public enum Operation : byte
        {
            OP_ADD,
            OP_REMOVE,
            OP_CLEAR
        }

        public Action<Operation, T> OnChange;

        protected readonly ISet<T> objects;

        public int Count => objects.Count;
        public bool IsReadOnly => !IsWritable();

        struct Change
        {
            internal Operation operation;
            internal T item;
        }

        readonly List<Change> changes = new List<Change>();

        int changesAhead;

        public SyncSet(ISet<T> objects)
        {
            this.objects = objects;
        }

        public override void Reset()
        {
            changes.Clear();
            changesAhead = 0;
            objects.Clear();
        }

        public override void ClearChanges() => changes.Clear();

        void AddOperation(Operation op, T oldItem, T newItem, bool checkAccess, bool shouldApplyChanges)
        {
            if (checkAccess && IsReadOnly)
                throw new InvalidOperationException("SyncSets can only be modified by the owner.");

            Change change = default;
            switch (op)
            {
                case Operation.OP_ADD:
                    change = new Change
                    {
                        operation = op,
                        item = newItem
                    };
                    break;
                case Operation.OP_REMOVE:
                    change = new Change
                    {
                        operation = op,
                        item = oldItem
                    };
                    break;
                case Operation.OP_CLEAR:
                    change = new Change
                    {
                        operation = op,
                        item = default
                    };
                    break;
            }

            if (shouldApplyChanges && IsRecording())
            {
                changes.Add(change);
                OnDirty?.Invoke();
            }

            bool hostInitialSpawnInHostMode = NetworkServer.activeHost && networkBehaviour.netIdentity.hostInitialSpawn;
            bool shouldFireActions = shouldApplyChanges || hostInitialSpawnInHostMode;

            if (shouldFireActions && NetworkServer.activeHost && networkBehaviour.syncDirection == SyncDirection.ServerToClient)
            {
                shouldFireActions = NetworkClient.spawned.ContainsKey(networkBehaviour.netIdentity.netId);
            }

            if (shouldFireActions)
            {
                if (NetworkClient.active && !NetworkServer.active && !NetworkClient.isSpawnFinished)
                {
                    Operation capturedOp = op;
                    T capturedOld = oldItem;
                    T capturedNew = newItem;

                    networkBehaviour.deferredSyncCollectionActions.Add(() =>
                        InvokeActions(capturedOp, capturedOld, capturedNew));
                }
                else
                {
                    InvokeActions(op, oldItem, newItem);
                }
            }
        }

        void AddOperation(Operation op, bool checkAccess) => AddOperation(op, default, default, checkAccess, true);

        void InvokeActions(Operation op, T oldItem, T newItem)
        {
            switch (op)
            {
                case Operation.OP_ADD:
                    OnAdd?.Invoke(newItem);
                    OnChange?.Invoke(op, newItem);
                    break;
                case Operation.OP_REMOVE:
                    OnRemove?.Invoke(oldItem);
                    OnChange?.Invoke(op, oldItem);
                    break;
                case Operation.OP_CLEAR:
                    OnClear?.Invoke();
                    OnChange?.Invoke(op, default);
                    break;
            }
        }

        public override void OnSerializeAll(NetworkWriter writer)
        {
            writer.WriteUInt((uint)objects.Count);

            foreach (T obj in objects)
                writer.Write(obj);

            writer.WriteUInt((uint)changes.Count);
        }

        public override void OnSerializeDelta(NetworkWriter writer)
        {
            writer.WriteUInt((uint)changes.Count);

            for (int i = 0; i < changes.Count; i++)
            {
                Change change = changes[i];
                writer.WriteByte((byte)change.operation);

                switch (change.operation)
                {
                    case Operation.OP_ADD:
                        writer.Write(change.item);
                        break;
                    case Operation.OP_REMOVE:
                        writer.Write(change.item);
                        break;
                    case Operation.OP_CLEAR:
                        break;
                }
            }
        }

        public override void OnDeserializeAll(NetworkReader reader)
        {
            int count = (int)reader.ReadUInt();

            objects.Clear();
            changes.Clear();

            for (int i = 0; i < count; i++)
            {
                T obj = reader.Read<T>();
                objects.Add(obj);
            }

            changesAhead = (int)reader.ReadUInt();
        }

        public override void OnDeserializeDelta(NetworkReader reader)
        {
            int changesCount = (int)reader.ReadUInt();

            for (int i = 0; i < changesCount; i++)
            {
                Operation operation = (Operation)reader.ReadByte();

                bool apply = changesAhead == 0;
                T oldItem = default;
                T newItem = default;

                switch (operation)
                {
                    case Operation.OP_ADD:
                        newItem = reader.Read<T>();
                        if (apply)
                        {
                            objects.Add(newItem);
                        }
                        AddOperation(Operation.OP_ADD, default, newItem, checkAccess: false, shouldApplyChanges: apply);
                        break;

                    case Operation.OP_REMOVE:
                        oldItem = reader.Read<T>();
                        if (apply)
                        {
                            objects.Remove(oldItem);
                        }
                        AddOperation(Operation.OP_REMOVE, oldItem, default, checkAccess: false, shouldApplyChanges: apply);
                        break;

                    case Operation.OP_CLEAR:
                        AddOperation(Operation.OP_CLEAR, default, default, checkAccess: false, shouldApplyChanges: apply);
                        if (apply)
                        {
                            objects.Clear();
                        }
                        break;
                }

                if (!apply)
                {
                    changesAhead--;
                }
            }
        }

        public bool Add(T item)
        {
            if (objects.Add(item))
            {
                AddOperation(Operation.OP_ADD, default, item, true, true);
                return true;
            }
            return false;
        }

        void ICollection<T>.Add(T item)
        {
            if (objects.Add(item))
                AddOperation(Operation.OP_ADD, default, item, true, true);
        }

        public void Clear()
        {
            AddOperation(Operation.OP_CLEAR, true);
            objects.Clear();
        }

        public bool Contains(T item) => objects.Contains(item);

        public void CopyTo(T[] array, int index) => objects.CopyTo(array, index);

        public bool Remove(T item)
        {
            if (objects.Remove(item))
            {
                AddOperation(Operation.OP_REMOVE, item, default, true, true);
                return true;
            }
            return false;
        }

        public IEnumerator<T> GetEnumerator() => objects.GetEnumerator();

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

        public void ExceptWith(IEnumerable<T> other)
        {
            if (other == this)
            {
                Clear();
                return;
            }

            foreach (T element in other)
                Remove(element);
        }

        public void IntersectWith(IEnumerable<T> other)
        {
            if (other is ISet<T> otherSet)
                IntersectWithSet(otherSet);
            else
            {
                HashSet<T> otherAsSet = new HashSet<T>(other);
                IntersectWithSet(otherAsSet);
            }
        }

        void IntersectWithSet(ISet<T> otherSet)
        {
            List<T> elements = new List<T>(objects);

            foreach (T element in elements)
                if (!otherSet.Contains(element))
                    Remove(element);
        }

        public bool IsProperSubsetOf(IEnumerable<T> other) => objects.IsProperSubsetOf(other);

        public bool IsProperSupersetOf(IEnumerable<T> other) => objects.IsProperSupersetOf(other);

        public bool IsSubsetOf(IEnumerable<T> other) => objects.IsSubsetOf(other);

        public bool IsSupersetOf(IEnumerable<T> other) => objects.IsSupersetOf(other);

        public bool Overlaps(IEnumerable<T> other) => objects.Overlaps(other);

        public bool SetEquals(IEnumerable<T> other) => objects.SetEquals(other);

        public void SymmetricExceptWith(IEnumerable<T> other)
        {
            if (other == this)
                Clear();
            else
                foreach (T element in other)
                    if (!Remove(element))
                        Add(element);
        }

        public void UnionWith(IEnumerable<T> other)
        {
            if (other != this)
                foreach (T element in other)
                    Add(element);
        }
    }

    public class SyncHashSet<T> : SyncSet<T>
    {
        public SyncHashSet() : this(EqualityComparer<T>.Default) { }
        public SyncHashSet(IEqualityComparer<T> comparer) : base(new HashSet<T>(comparer ?? EqualityComparer<T>.Default)) { }

        public new HashSet<T>.Enumerator GetEnumerator() => ((HashSet<T>)objects).GetEnumerator();
    }

    public class SyncSortedSet<T> : SyncSet<T>
    {
        public SyncSortedSet() : this(Comparer<T>.Default) { }
        public SyncSortedSet(IComparer<T> comparer) : base(new SortedSet<T>(comparer ?? Comparer<T>.Default)) { }

        public new SortedSet<T>.Enumerator GetEnumerator() => ((SortedSet<T>)objects).GetEnumerator();
    }
}
