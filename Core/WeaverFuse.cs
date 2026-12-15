namespace Mirror
{
    public static class WeaverFuse
    {
        public static bool Weaved() =>
#if UNITY_2020_3_OR_NEWER
            false;
#else
            true;
#endif
    }
}
