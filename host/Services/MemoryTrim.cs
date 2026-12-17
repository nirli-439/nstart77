using System.Runtime;

namespace RaycastPersonal.Services;

/// <summary>Gives memory back to Windows after a known large, rare release (startup, re-index, closed windows).</summary>
internal static class MemoryTrim
{
    public static void AfterLargeRelease()
    {
        GCSettings.LargeObjectHeapCompactionMode = GCLargeObjectHeapCompactionMode.CompactOnce;
        GC.Collect(GC.MaxGeneration, GCCollectionMode.Aggressive, blocking: true, compacting: true);
    }
}
