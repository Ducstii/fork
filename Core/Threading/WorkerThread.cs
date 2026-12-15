using System;
using System.Diagnostics;
using System.Threading;
using UnityEngine.Profiling;
using Debug = UnityEngine.Debug;

namespace Mirror
{
    public class WorkerThread
    {
        readonly Thread thread;

        protected volatile bool active;

        readonly Stopwatch watch = new Stopwatch();

        public Action Init;
        public Func<bool> Tick;
        public Action Cleanup;

        public WorkerThread(string identifier)
        {
            thread = new Thread(
                () => Guard(identifier)
            );
            thread.IsBackground = true;
        }

        public void Start()
        {
            if (thread.IsAlive)
            {
                Debug.LogWarning("WorkerThread is still active, can't start it again.");
                return;
            }

            active = true;
            thread.Start();
        }

        public virtual void SignalStop() => active = false;

        public bool StopBlocking(float timeout)
        {
            if (!thread.IsAlive) return true;

            watch.Restart();

            SignalStop();

            while (IsAlive)
            {
                Thread.Sleep(0);

                if (watch.Elapsed.TotalSeconds >= timeout)
                {
                    Interrupt();
                    return false;
                }
            }
            return true;
        }

        public bool IsAlive => thread.IsAlive;

        public void Interrupt() => thread.Interrupt();

        void OnInit()    => Init?.Invoke();
        bool OnTick()    => Tick?.Invoke() ?? false;
        void OnCleanup() => Cleanup?.Invoke();

        public void Guard(string identifier)
        {
            ThreadLog.RegisterThread(Thread.CurrentThread.ManagedThreadId);

            try
            {
                Debug.Log($"{identifier}: started.");

                Profiler.BeginThreadProfiling("Mirror Worker Threads", $"{identifier}");

                OnInit();

                while (active)
                {
                    if (!OnTick()) break;
                }
            }
            catch (ThreadInterruptedException)
            {
                Debug.Log($"{identifier}: interrupted. That's okay.");
            }
            catch (ThreadAbortException)
            {
                Debug.LogWarning($"{identifier}: aborted. This may happen after domain reload. That's okay.");
            }
            catch (Exception e)
            {
                Debug.LogException(e);
            }
            finally
            {
                active = false;
                OnCleanup();

                Profiler.EndThreadProfiling();

                Debug.Log($"{identifier}: ended.");

                ThreadLog.UnregisterThread(Thread.CurrentThread.ManagedThreadId);
            }
        }
    }
}
