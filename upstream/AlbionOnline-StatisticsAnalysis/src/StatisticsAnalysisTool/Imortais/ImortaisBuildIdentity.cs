namespace StatisticsAnalysisTool.Imortais;

// The private GitHub workflow stamps this file with the exact commit built.
// Local developer builds retain an explicit unknown marker.
public static class ImortaisBuildIdentity
{
    public const string Version = "v0.7.8";
    public const string Commit = "7c2dc9929c2810e2d2ef4199d1f798da5fc80c3d";
    public static string Display => Version + " · commit " + Commit;
}
