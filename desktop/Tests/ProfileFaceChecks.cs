using Avalonia.Media.Imaging;
using JimmCL.Desktop;
using JimmCL.Desktop.Game;
using JimmCL.Desktop.Skins;
using JimmCL.Desktop.Social;

internal static class ProfileFaceChecks
{
    public static void Run(Action<bool,string> require)
    {
        var folder = Directory.CreateTempSubdirectory("friends-portrait-");
        MainWindow? window = null;
        try
        {
            var settings = LocalState.Load(folder.FullName);
            settings.UpdateMode = 2;
            settings.Animations = false;
            window = new MainWindow(folder.FullName,settings);
            using var ctx = new DesktopContext(window,folder.FullName,settings);
            string key = new('a',64);
            string url = "https://textures.minecraft.net/texture/" + key;
            string file = Path.Combine(folder.CreateSubdirectory("avatars").FullName,key + ".png");
            settings.ProfileSkin = url;
            settings.ProfileName = "Demo_Player";
            settings.ProfileIssuer = Accounts.Client;
            settings.PreferMicrosoft = true;
            settings.Microsoft = true;
            require(ProfileFace.Read(ctx) == "","no portrait before the skin is cached");
            File.Copy(Path.Combine(AppContext.BaseDirectory,"Images","Skins","Alex.png"),file);
            string face = ProfileFace.Read(ctx);
            require(ProfileFace.Valid(face) && Convert.FromBase64String(face).Length == 192 &&
                ProfileFace.Decode(face) is { Width: 8, Height: 8 },"official cached skin becomes an 8 by 8 portrait");
            settings.PreferMicrosoft = false;
            require(ProfileFace.Read(ctx) == "","offline account does not inherit a Microsoft portrait");
            settings.PreferMicrosoft = true;
            settings.ProfileIssuer = "different-issuer";
            require(ProfileFace.Read(ctx) == "","reject a different issuer");
            settings.ProfileIssuer = Accounts.Client;
            settings.Microsoft = false;
            require(ProfileFace.Read(ctx) == "","signed-out account does not retain its portrait");
            settings.Microsoft = true;
            settings.ProfileName = "";
            require(ProfileFace.Read(ctx) == "","empty profile");
            settings.ProfileName = "Demo_Player";
            foreach (string invalid in new[] { file, url.Replace("https:","http:"), url.Replace(".net/",".net.invalid/"),
                url + "?redirect=1", url.Replace("/texture/","/texture/extra/") })
            {
                settings.ProfileSkin = invalid;
                require(ProfileFace.Read(ctx) == "","reject invalid avatar source");
            }
            settings.ProfileSkin = url;
            File.WriteAllBytes(file,[1,2,3]);
            require(ProfileFace.Read(ctx) == "","corrupt cache falls back to the selected avatar");
            foreach (string? invalid in new string?[] { null,"",face[..255],face+"A",face[..255]+"=",face[..255]+" ",face[..255]+"!" })
                require(!ProfileFace.Valid(invalid),"reject invalid avatar payload");

            // Synthetic legacy fixture with a transparent corner, an opaque red
            // hat pixel over blue and a second uncovered blue pixel.
            var pixels = new byte[64*32*4];
            void Set(int x,int y,byte b,byte g,byte r,byte a) =>
                new byte[] { b,g,r,a }.CopyTo(pixels,(y*64+x)*4);
            Set(8,8,255,0,0,255);
            Set(9,8,255,0,0,255);
            Set(40,8,0,0,255,255);
            Set(41,8,0,255,0,0);
            Set(10,8,0,255,0,0);
            using (var bitmap = SkinImage.CreateBitmap(new(64,32,pixels),false))
            using (var output = File.Create(file))
                bitmap.Save(output,new PngBitmapEncoderOptions());
            var portrait = ProfileFace.Decode(ProfileFace.Read(ctx));
            require(portrait.Pixels.AsSpan(0,12).SequenceEqual(new byte[] { 0,0,255,255, 255,0,0,255, 0,0,0,255 }),
                "opaque hat, transparent hat and hidden RGB removal");
        }
        finally
        {
            window?.Close();
            folder.Delete(true);
        }
    }
}
