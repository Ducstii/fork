using UnityEngine;
using System.Collections.Generic;

namespace Mirror
{
    struct LogEntry
    {
        public string message;
        public LogType type;

        public LogEntry(string message, LogType type)
        {
            this.message = message;
            this.type = type;
        }
    }

    public class GUIConsole : MonoBehaviour
    {
        public int height = 80;
        public int offsetY = 10;

        public int maxLogCount = 50;

        public bool showInEditor = false;

        readonly Queue<LogEntry> log = new Queue<LogEntry>();

        [Tooltip("Hotkey to show/hide the console at runtime\nBack Quote is usually on the left above Tab\nChange with caution - F keys are generally already taken in Browsers")]
        public KeyCode hotKey = KeyCode.BackQuote;

        bool visible;
        Vector2 scroll = Vector2.zero;

        bool show => !Application.isEditor || showInEditor;

        void Awake()
        {
            if (show)
                Application.logMessageReceived += OnLog;
        }

        void OnLog(string message, string stackTrace, LogType type)
        {
            bool isImportant = type == LogType.Error || type == LogType.Exception || type == LogType.Warning;

            if (isImportant && !string.IsNullOrWhiteSpace(stackTrace))
                message += $"\n{stackTrace}";

            log.Enqueue(new LogEntry(message, type));

            if (log.Count > maxLogCount)
                log.Dequeue();

            if (isImportant)
                visible = true;

            scroll.y = float.MaxValue;
        }

        void Update()
        {
            if (show && Input.GetKeyDown(hotKey))
                visible = !visible;
        }

#if !UNITY_SERVER || UNITY_EDITOR
        void OnGUI()
        {
            if (!visible) return;

            int offsetX = 430 + 20;

            GUILayout.BeginArea(new Rect(offsetX, offsetY, Screen.width - offsetX - 10, height));

            scroll = GUILayout.BeginScrollView(scroll, "Box", GUILayout.Width(Screen.width - offsetX - 10), GUILayout.Height(height));
            foreach (LogEntry entry in log)
            {
                if (entry.type == LogType.Error || entry.type == LogType.Exception)
                    GUI.color = Color.red;
                else if (entry.type == LogType.Warning)
                    GUI.color = Color.yellow;

                GUILayout.Label(entry.message);
                GUI.color = Color.white;
            }
            GUILayout.EndScrollView();

            GUILayout.EndArea();
        }
#endif
    }
}
