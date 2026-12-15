namespace Mirror
{
    public struct TimeSnapshot : Snapshot
    {
        public double remoteTime { get; set; }
        public double localTime { get; set; }

        public double remoteScaledTime;

        public TimeSnapshot(double remoteTime, double localTime, double remoteScaledTime = 0)
        {
            this.remoteTime = remoteTime;
            this.localTime = localTime;
            this.remoteScaledTime = remoteScaledTime;
        }
    }
}
