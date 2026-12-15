using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Net;
using System.Runtime.CompilerServices;
using UnityEngine;

namespace Mirror
{
    public static class Extensions
    {
        public static string ToHexString(this ArraySegment<byte> segment) =>
            BitConverter.ToString(segment.Array, segment.Offset, segment.Count);

        public static int GetStableHashCode(this string text)
        {
            unchecked
            {
                uint hash = 0x811c9dc5;
                uint prime = 0x1000193;

                for (int i = 0; i < text.Length; ++i)
                {
                    byte value = (byte)text[i];
                    hash = hash ^ value;
                    hash *= prime;
                }

                return (int)hash;
            }
        }

        public static ushort GetStableHashCode16(this string text)
        {
            int hash = GetStableHashCode(text);

            return (ushort)((hash >> 16) ^ hash);
        }

        public static string GetMethodName(this Delegate func)
        {
#if NETFX_CORE
            return func.GetMethodInfo().Name;
#else
            return func.Method.Name;
#endif
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void CopyTo<T>(this IEnumerable<T> source, List<T> destination)
        {
            destination.AddRange(source);
        }

#if !UNITY_2021_OR_NEWER
        public static bool TryDequeue<T>(this Queue<T> source, out T element)
        {
            if (source.Count > 0)
            {
                element = source.Dequeue();
                return true;
            }

            element = default;
            return false;
        }
#endif

#if !UNITY_2021_OR_NEWER
        public static void Clear<T>(this ConcurrentQueue<T> source)
        {
            int count = source.Count;
            for (int i = 0; i < count; ++i)
            {
                source.TryDequeue(out _);
            }
        }
#endif

#if !UNITY_2021_3_OR_NEWER
        public static void GetPositionAndRotation(this Transform transform, out Vector3 position, out Quaternion rotation)
        {
            position = transform.position;
            rotation = transform.rotation;
        }

        public static void SetPositionAndRotation(this Transform transform, Vector3 position, Quaternion rotation)
        {
            transform.position = position;
            transform.rotation = rotation;
        }

        public static void GetLocalPositionAndRotation(this Transform transform, out Vector3 position, out Quaternion rotation)
        {
            position = transform.localPosition;
            rotation = transform.localRotation;
        }

        public static void SetLocalPositionAndRotation(this Transform transform, Vector3 position, Quaternion rotation)
        {
            transform.localPosition = position;
            transform.localRotation = rotation;
        }
#endif

        public static string PrettyAddress(this IPEndPoint endPoint)
        {
            if (endPoint == null) return "";

            return
                endPoint.Address.IsIPv4MappedToIPv6
                ? endPoint.Address.MapToIPv4().ToString()
                : endPoint.Address.ToString();
        }
    }
}
