using System.Collections.Concurrent;
using System.Threading;
using UnityEngine;

namespace Mirror
{
    public static class ThreadLog
    {
        struct LogEntry
        {
            public int     threadId;
            public LogType type;
            public string  message;
            public string  stackTrace;

            public LogEntry(int threadId, LogType type, string message, string stackTrace)
            {
                this.threadId = threadId;
                this.type = type;
                this.message = message;
                this.stackTrace = stackTrace;
            }
        }

        static readonly ConcurrentQueue<LogEntry> logs =
            new ConcurrentQueue<LogEntry>();

        static int mainThreadId;

        static readonly ConcurrentDictionary<int, byte> mirrorThreadIds =
            new ConcurrentDictionary<int, byte>();

#if !UNITY_EDITOR
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        static void Initialize()
        {

            mainThreadId = Thread.CurrentThread.ManagedThreadId;

            Application.logMessageReceivedThreaded -= OnLog;
            Application.logMessageReceivedThreaded += OnLog;

            NetworkLoop.OnLateUpdate -= OnLateUpdate;
            NetworkLoop.OnLateUpdate += OnLateUpdate;

            Debug.Log("ThreadLog initialized.");
        }
#endif

        static bool IsMainThread() =>
            Thread.CurrentThread.ManagedThreadId == mainThreadId;

        static void OnLog(string message, string stackTrace, LogType type)
        {
            if (IsMainThread()) return;

            if (!mirrorThreadIds.ContainsKey(Thread.CurrentThread.ManagedThreadId)) return;

            logs.Enqueue(new LogEntry(Thread.CurrentThread.ManagedThreadId, type, message, stackTrace));
        }

        static void OnLateUpdate()
        {
            while (logs.TryDequeue(out LogEntry entry))
            {
                switch (entry.type)
                {
                    case LogType.Log:
                        Debug.Log($"[Thread{entry.threadId}] {entry.message}\n{entry.stackTrace}");
                        break;
                    case LogType.Warning:
                        Debug.LogWarning($"[Thread{entry.threadId}] {entry.message}\n{entry.stackTrace}");
                        break;
                    case LogType.Error:
                        Debug.LogError($"[Thread{entry.threadId}] {entry.message}\n{entry.stackTrace}");
                        break;
                    case LogType.Exception:
                        Debug.LogError($"[Thread{entry.threadId}] {entry.message}\n{entry.stackTrace}");
                        break;
                    case LogType.Assert:
                        Debug.LogAssertion($"[Thread{entry.threadId}] {entry.message}\n{entry.stackTrace}");
                        break;
                }
            }
        }

        internal static void RegisterThread(int threadId) =>
            mirrorThreadIds[threadId] = 0;

        internal static void UnregisterThread(int threadId) =>
            mirrorThreadIds.TryRemove(threadId, out _);
    }
}
