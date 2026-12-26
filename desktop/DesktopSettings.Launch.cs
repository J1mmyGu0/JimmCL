namespace JimmCL.Desktop;

public sealed partial class DesktopSettings
{
    public string GameTitle { get; set; } = "";
    public string GameInfo { get; set; } = "JimmCL";
    public int GamePriority { get; set; } = 1;
    public bool AutoMemory { get; set; }
    public bool OptimizeMemory { get; set; }
}
