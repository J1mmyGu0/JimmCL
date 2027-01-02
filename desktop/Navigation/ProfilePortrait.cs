using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using JimmCL.Desktop.Game;
using JimmCL.Desktop.Skins;

namespace JimmCL.Desktop;

public sealed partial class MainWindow
{
    // The Microsoft portrait uses the local home-avatar cache.
    event Action? PortraitCacheChanged;

    internal Control ProfilePortrait()
    {
        var face = PortraitLayer(56);
        var hat = PortraitLayer(64);
        face.Name = "MyProfileFace";
        hat.Name = "MyProfileHat";
        var host = new Grid
        {
            Name = "MyProfilePortrait",Width = 64,Height = 64,
            HorizontalAlignment = HorizontalAlignment.Center,IsHitTestVisible = false,
            Children = { face,hat }
        };
        var painter = new PortraitPaint(face,hat);
        bool attached = false;
        int generation = 0;
        void DefaultPortrait()
        {
            if (!painter.Paint(Path.Combine(AppContext.BaseDirectory,"Images","Skins","Steve.png"))) painter.Clear();
        }
#if !JIMMCL_ONLINE_ONLY
        CancellationTokenSource? pending = null;
        async Task PaintProviderAsync(GameAccount account)
        {
            using var request = pending = new CancellationTokenSource();
            var portrait = await ProviderPortrait.LoadAsync(ctx,account,request.Token);
            if (pending != request) return;
            pending = null;
            if (portrait != null && attached && !request.IsCancellationRequested && ReferenceEquals(ctx.Account,account))
                painter.PaintPixels(portrait.Face,portrait.Hat);
        }
#endif
        void Paint()
        {
            if (!attached) return;
#if !JIMMCL_ONLINE_ONLY
            pending?.Cancel();
            if (ctx.Accounts.SelectedProvider != null)
            {
                DefaultPortrait();
                if (ctx.Account is { AuthServer: not null } account) _ = PaintProviderAsync(account);
                return;
            }
#endif
            if (ctx.Accounts.HasProfile)
            {
                if (ctx.CurrentAppliedSkin is { } applied && painter.PaintBytes(applied)) return;
                if (MinecraftSkinClient.TextureUri(S.ProfileSkin) is { } texture)
                {
                    string folder = Path.Combine(ctx.Data,"avatars");
                    string file = Path.Combine(folder,texture.Segments[2] + ".png");
                    try
                    {
                        if (Directory.Exists(folder) && File.Exists(file) &&
                            (File.GetAttributes(folder) & FileAttributes.ReparsePoint) == 0 &&
                            (File.GetAttributes(file) & FileAttributes.ReparsePoint) == 0 && painter.Paint(file)) return;
                    }
                    catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
                }
            }
            else if (!LaunchPolicy.OnlineOnly && painter.Paint(ctx.OfflineSkinPath)) return;
            DefaultPortrait();
        }
        void Refresh()
        {
            int ticket = generation;
            if (Dispatcher.UIThread.CheckAccess()) Paint();
            else Dispatcher.UIThread.Post(() => { if (ticket == generation) Paint(); });
        }
        host.AttachedToVisualTree += (_,_) =>
        {
            if (attached) return;
            attached = true;
            generation++;
            ctx.Accounts.ProfileChanged += Refresh;
            ctx.SkinChanged += Refresh;
            PortraitCacheChanged += Refresh;
            Refresh();
        };
        host.DetachedFromVisualTree += (_,_) =>
        {
            attached = false;
            generation++;
#if !JIMMCL_ONLINE_ONLY
            pending?.Cancel();
            pending = null;
#endif
            ctx.Accounts.ProfileChanged -= Refresh;
            ctx.SkinChanged -= Refresh;
            PortraitCacheChanged -= Refresh;
            painter.Clear();
        };
        return host;
    }

    // Pure face/hat extraction shared by the home and menu portraits. Preserve
    // the original scaled crops and opaque legacy-overlay detection.
    internal static (SkinTexture Face,SkinTexture? Hat)? PortraitPixels(SkinTexture texture)
    {
        if (texture.Width < 32 || texture.Height < 32) return null;
        static (byte B,byte G,byte R,byte A) Pixel(SkinTexture source,int x,int y)
        {
            int offset = (y*source.Width+x)*4;
            return (source.Pixels[offset],source.Pixels[offset+1],source.Pixels[offset+2],source.Pixels[offset+3]);
        }
        static SkinTexture? Crop(SkinTexture source,int x,int y)
        {
            int size = Math.Max(1,source.Width/8);
            if (x < 0 || y < 0 || x+size > source.Width || y+size > source.Height) return null;
            var pixels = new byte[size*size*4];
            for (int row=0;row<size;row++)
                Buffer.BlockCopy(source.Pixels,((y+row)*source.Width+x)*4,pixels,row*size*4,size*4);
            return new(size,size,pixels);
        }
        int unit = Math.Max(1,(int)Math.Round(texture.Width/64d));
        var face = Crop(texture,unit*8,unit*8);
        if (face is null) return null;
        SkinTexture? hat = null;
        if (texture.Width >= 64 && unit*41 < texture.Width && unit*9 < texture.Height)
        {
            var p1 = Pixel(texture,1,1);
            var p2 = Pixel(texture,texture.Width-1,texture.Height-1);
            var p3 = Pixel(texture,texture.Width-2,texture.Height/2-2);
            var head = Pixel(texture,unit*41,unit*9);
            if (p1.A == 0 || p2.A == 0 || p3.A == 0 || (p1 != head && p2 != head && p3 != head))
                hat = Crop(texture,unit*40,unit*8);
        }
        return (face,hat);
    }

    sealed class PortraitPaint(Image face,Image hat)
    {
        Bitmap? faceBitmap,hatBitmap;

        internal bool Paint(string path)
        {
            try
            {
                if (!File.Exists(path)) return false;
                using var stream = File.OpenRead(path);
                if (stream.Length is < 33 or > SkinImage.MaxFileBytes) return false;
                var bytes = new byte[(int)stream.Length];
                stream.ReadExactly(bytes);
                return PaintBytes(bytes);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
        }

        internal bool PaintBytes(byte[] bytes)
        {
            try
            {
                return PortraitPixels(SkinImage.Decode(bytes)) is { } pixels && PaintPixels(pixels.Face,pixels.Hat);
            }
            catch (Exception e) when (e is not OutOfMemoryException) { return false; }
        }

        internal bool PaintPixels(SkinTexture head,SkinTexture? overlay)
        {
            Bitmap? nextFace = null,nextHat = null;
            try
            {
                nextFace = SkinImage.CreateBitmap(head,premultiplied:false);
                if (overlay != null) nextHat = SkinImage.CreateBitmap(overlay,premultiplied:false);
                Clear();
                faceBitmap = nextFace;
                hatBitmap = nextHat;
                face.Source = faceBitmap;
                hat.Source = hatBitmap;
                return true;
            }
            catch (Exception e) when (e is not OutOfMemoryException)
            {
                nextFace?.Dispose(); nextHat?.Dispose();
                return false;
            }
        }

        internal void Clear()
        {
            face.Source = hat.Source = null;
            faceBitmap?.Dispose(); hatBitmap?.Dispose();
            faceBitmap = hatBitmap = null;
        }
    }
}
