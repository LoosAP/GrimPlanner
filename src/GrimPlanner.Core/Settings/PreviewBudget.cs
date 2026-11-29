namespace GrimPlanner.Core.Settings;

/// <summary>Decides how many triangles a preview may have on this machine.</summary>
public static class PreviewBudget
{
    /// <summary>
    /// Rough check from the adapter name the renderer reports: NVIDIA GeForce/RTX/Quadro, AMD Radeon
    /// RX/Pro and Intel Arc count as dedicated; "Radeon Graphics"/"Radeon(TM) Graphics" and Intel
    /// UHD/Iris are integrated.
    /// </summary>
    public static bool IsDedicatedGpu(string adapterName)
    {
        var name = adapterName.ToLowerInvariant();
        if (name.Contains("nvidia") || name.Contains("geforce") || name.Contains("quadro") || name.Contains("rtx"))
        {
            return true;
        }
        if (name.Contains("intel"))
        {
            return name.Contains("arc");
        }
        if (name.Contains("radeon"))
        {
            return name.Contains(" rx") || name.Contains("radeon pro") || name.Contains("vega 56") || name.Contains("vega 64");
        }
        return false;
    }

    /// <summary>Triangle limit for a 3D preview, or null for no limit (full detail).</summary>
    public static int? TriangleLimit(AppSettings settings, string adapterName) => settings.Quality switch
    {
        PreviewQuality.Full => null,
        PreviewQuality.Reduced => settings.ReducedTriangles,
        _ => IsDedicatedGpu(adapterName) ? null : settings.ReducedTriangles,
    };
}
