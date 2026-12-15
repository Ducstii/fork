using System;
using System.Collections;
using System.Collections.Generic;

namespace Mirror
{
    public class SyncList<T> : SyncObject, IList<T>, IReadOnlyList<T>
    {
        public Action<int> OnAdd;

        public Action<int> OnInsert;

        public Action<int, T> OnSet;

        public Action<int, T> OnRemove;

        public Action OnClear;

        public enum Operation : byte
        {
            OP_ADD,
            OP_SET,
            OP_INSERT,
            OP_REMOVEAT,
            OP_CLEAR
        }

        public Action<Operation, int, T> OnChange;

        public Action<Operation, int, T, T> Callback;

        readonly IList<T> objects;
        readonly IEqualityComparer<T> comparer;

        public int Count => objects.Count;
        public bool IsReadOnly => !IsWritable();

        struct Change
        {
            internal Operation operation;
            internal int index;
            internal T item;
        }

        readonly List<Change> changes = new List<Change>();

        int changesAhead;

        public SyncList() : this(EqualityComparer<T>.Default) { }

        public SyncList(IEqualityComparer<T> comparer)
        {
            this.comparer = comparer ?? EqualityComparer<T>.Default;
            objects = new List<T>();
        }

        public SyncList(IList<T> objects, IEqualityComparer<T> comparer = null)
        {
            this.comparer = comparer ?? EqualityComparer<T>.Default;
            this.objects = objects;
        }

        public override void ClearChanges() => changes.Clear();

        public override void Reset()
        {
            changes.Clear();
            changesAhead = 0;
            objects.Clear();
        }

        void AddOperation(Operation op, int itemIndex, T oldItem, T newItem, bool checkAccess, bool shouldApplyChanges)
        {
            if (checkAccess && IsReadOnly)
                throw new InvalidOperationException("Synclists can only be modified by the owner.");

            Change change = new Change
            {
                operation = op,
                index = itemIndex,
                item = newItem
            };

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
                    int capturedIndex = itemIndex;
                    T capturedOld = oldItem;
                    T capturedNew = newItem;

                    networkBehaviour.deferredSyncCollectionActions.Add(() =>
                        InvokeActions(capturedOp, capturedIndex, capturedOld, capturedNew));
                }
                else
                {
                    InvokeActions(op, itemIndex, oldItem, newItem);
                }
            }
        }

        void InvokeActions(Operation op, int itemIndex, T oldItem, T newItem)
        {
            switch (op)
            {
                case Operation.OP_ADD:
                    OnAdd?.Invoke(itemIndex);
                    OnChange?.Invoke(op, itemIndex, newItem);
                    Callback?.Invoke(op, itemIndex, oldItem, newItem);
                    break;
                case Operation.OP_INSERT:
                    OnInsert?.Invoke(itemIndex);
                    OnChange?.Invoke(op, itemIndex, newItem);
                    Callback?.Invoke(op, itemIndex, oldItem, newItem);
                    break;
                case Operation.OP_SET:
                    OnSet?.Invoke(itemIndex, oldItem);
                    OnChange?.Invoke(op, itemIndex, oldItem);
                    Callback?.Invoke(op, itemIndex, oldItem, newItem);
                    break;
                case Operation.OP_REMOVEAT:
                    OnRemove?.Invoke(itemIndex, oldItem);
                    OnChange?.Invoke(op, itemIndex, oldItem);
                    Callback?.Invoke(op, itemIndex, oldItem, newItem);
                    break;
                case Operation.OP_CLEAR:
                    OnClear?.Invoke();
                    OnChange?.Invoke(op, itemIndex, default);
                    Callback?.Invoke(op, itemIndex, default, default);
                    break;
            }
        }

        public override void OnSerializeAll(NetworkWriter writer)
        {
            writer.WriteUInt((uint)objects.Count);

            for (int i = 0; i < objects.Count; i++)
            {
                T obj = objects[i];
                writer.Write(obj);
            }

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

                    case Operation.OP_CLEAR:
                        break;

                    case Operation.OP_REMOVEAT:
                        writer.WriteUInt((uint)change.index);
                        break;

                    case Operation.OP_INSERT:
                    case Operation.OP_SET:
                        writer.WriteUInt((uint)change.index);
                        writer.Write(change.item);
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
                int index = 0;
                T oldItem = default;
                T newItem = default;

                switch (operation)
                {
                    case Operation.OP_ADD:
                        newItem = reader.Read<T>();
                        if (apply)
                        {
                            index = objects.Count;
                            objects.Add(newItem);
                        }
                        else
                        {
                            index = objects.Count - 1;
                        }
                        AddOperation(Operation.OP_ADD, index, default, newItem, checkAccess: false, shouldApplyChanges: apply);
                        break;

                    case Operation.OP_CLEAR:
                        AddOperation(Operation.OP_CLEAR, 0, default, default, checkAccess: false, shouldApplyChanges: apply);
                        if (apply)
                        {
                            objects.Clear();
                        }
                        break;

                    case Operation.OP_INSERT:
                        index = (int)reader.ReadUInt();
                        newItem = reader.Read<T>();
                        if (apply)
                        {
                            objects.Insert(index, newItem);
                        }
                        AddOperation(Operation.OP_INSERT, index, default, newItem, checkAccess: false, shouldApplyChanges: apply);
                        break;

                    case Operation.OP_REMOVEAT:
                        index = (int)reader.ReadUInt();
                        if (apply)
                        {
                            oldItem = objects[index];
                            objects.RemoveAt(index);
                        }
                        else
                        {
                            oldItem = index < objects.Count ? objects[index] : default;
                        }
                        AddOperation(Operation.OP_REMOVEAT, index, oldItem, default, checkAccess: false, shouldApplyChanges: apply);
                        break;

                    case Operation.OP_SET:
                        index = (int)reader.ReadUInt();
                        newItem = reader.Read<T>();
                        if (apply)
                        {
                            oldItem = objects[index];
                            objects[index] = newItem;
                        }
                        else
                        {
                            oldItem = index < objects.Count ? objects[index] : default;
                        }
                        AddOperation(Operation.OP_SET, index, oldItem, newItem, checkAccess: false, shouldApplyChanges: apply);
                        break;
                }

                if (!apply)
                {
                    changesAhead--;
                }
            }
        }

        public void Add(T item)
        {
            objects.Add(item);
            AddOperation(Operation.OP_ADD, objects.Count - 1, default, item, true, true);
        }

        public void AddRange(IEnumerable<T> range)
        {
            foreach (T entry in range)
                Add(entry);
        }

        public void Clear()
        {
            AddOperation(Operation.OP_CLEAR, 0, default, default, true, true);
            objects.Clear();
        }

        public bool Contains(T item) => IndexOf(item) >= 0;

        public void CopyTo(T[] array, int index) => objects.CopyTo(array, index);

        public int IndexOf(T item)
        {
            for (int i = 0; i < objects.Count; ++i)
                if (comparer.Equals(item, objects[i]))
                    return i;
            return -1;
        }

        public int FindIndex(Predicate<T> match)
        {
            for (int i = 0; i < objects.Count; ++i)
                if (match(objects[i]))
                    return i;
            return -1;
        }

        public T Find(Predicate<T> match)
        {
            int i = FindIndex(match);
            return (i != -1) ? objects[i] : default;
        }

        public List<T> FindAll(Predicate<T> match)
        {
            List<T> results = new List<T>();
            for (int i = 0; i < objects.Count; ++i)
                if (match(objects[i]))
                    results.Add(objects[i]);
            return results;
        }

        public void Insert(int index, T item)
        {
            objects.Insert(index, item);
            AddOperation(Operation.OP_INSERT, index, default, item, true, true);
        }

        public void InsertRange(int index, IEnumerable<T> range)
        {
            foreach (T entry in range)
            {
                Insert(index, entry);
                index++;
            }
        }

        public bool Remove(T item)
        {
            int index = IndexOf(item);
            bool result = index >= 0;
            if (result)
                RemoveAt(index);

            return result;
        }

        public void RemoveAt(int index)
        {
            T oldItem = objects[index];
            objects.RemoveAt(index);
            AddOperation(Operation.OP_REMOVEAT, index, oldItem, default, true, true);
        }

        public int RemoveAll(Predicate<T> match)
        {
            List<T> toRemove = new List<T>();
            for (int i = 0; i < objects.Count; ++i)
                if (match(objects[i]))
                    toRemove.Add(objects[i]);

            foreach (T entry in toRemove)
                Remove(entry);

            return toRemove.Count;
        }

        public T this[int i]
        {
            get => objects[i];
            set
            {
                if (!comparer.Equals(objects[i], value))
                {
                    T oldItem = objects[i];
                    objects[i] = value;
                    AddOperation(Operation.OP_SET, i, oldItem, value, true, true);
                }
            }
        }

        public Enumerator GetEnumerator() => new Enumerator(this);

        IEnumerator<T> IEnumerable<T>.GetEnumerator() => new Enumerator(this);

        IEnumerator IEnumerable.GetEnumerator() => new Enumerator(this);

        public struct Enumerator : IEnumerator<T>
        {
            readonly SyncList<T> list;
            int index;

            public T Current { get; private set; }

            public Enumerator(SyncList<T> list)
            {
                this.list = list;
                index = -1;
                Current = default;
            }

            public bool MoveNext()
            {
                if (++index >= list.Count)
                    return false;

                Current = list[index];
                return true;
            }

            public void Reset() => index = -1;
            object IEnumerator.Current => Current;
            public void Dispose() { }
        }
    }
}
