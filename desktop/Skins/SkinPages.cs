using Avalonia.Controls;

namespace JimmCL.Desktop.Skins;

public class SkinPages(DesktopContext context)
{
    private readonly WardrobeStore _store = new(context);
    private readonly LittleSkinClient _littleSkin = new(context);
    private readonly MinecraftSkinClient _minecraft = new(context);

    public Control Wardrobe(bool capes = false) =>
        new WardrobeView(context, _store, _littleSkin, _minecraft).Build(false, capes);

    public Control Browse() =>
        new WardrobeView(context, _store, _littleSkin, _minecraft).Build(true);
}
