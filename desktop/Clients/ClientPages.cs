using Avalonia.Controls;

namespace JimmCL.Desktop.Clients;

public class ClientPages(DesktopContext context)
{
    private HorizonPage? horizon;
    private LunarPage? lunar;
    public Control Horizon() => (horizon = new HorizonPage(context)).Build();

    public Control Lunar() => (lunar = new LunarPage(context)).Build();

    internal async Task LaunchSelectedAsync(string kind)
    {
        if (kind == "horizon" && horizon != null) await horizon.LaunchSelectedAsync();
        if (kind == "lunar" && lunar != null) await lunar.LaunchSelectedAsync();
    }
}
