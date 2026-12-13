using System;

namespace AILauncher.Services
{
    // Passive progress is not the trigger: only a complete, continuous dwell can yield an id.
    internal sealed class HoverGate
    {
        public const int DelayMs = 3000;
        public string ActiveId { get; private set; }
        private long _started;

        public void Enter(string id, long now)
        {
            ActiveId = id;
            _started = now;
        }
        public double Progress(long now)
        {
            return ActiveId == null ? 0 : Math.Max(0, Math.Min(1, (now - _started) / (double)DelayMs));
        }
        public bool Take(string currentId, long now)
        {
            if (ActiveId == null || currentId != ActiveId) { Cancel(); return false; }
            if (Progress(now) < 1) return false;
            Cancel();
            return true;
        }
        public void Cancel() { ActiveId = null; }
    }
}
