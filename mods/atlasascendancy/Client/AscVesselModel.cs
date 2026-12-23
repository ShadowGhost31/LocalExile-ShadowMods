namespace LocalExile.Mods.AtlasAscendancy.Client;

// The Void Hunger vessel without the game: the level it shows, where it sits and which texture parts draw it.

/// <summary>A baked texture of the vessel.</summary>
enum VesselTexture { Back, Body, Surface, Top, Glow }

/// <summary>A textured rectangle in screen pixels; the tint is ABGR.</summary>
readonly record struct VesselQuad(VesselTexture Texture, float X0, float Y0, float X1, float Y1,
    float U0, float V0, float U1, float V1, uint Tint);

readonly record struct VesselRect(float X0, float Y0, float X1, float Y1)
{
    public float Width => X1 - X0;
    public float Height => Y1 - Y0;
    public bool Contains(float x, float y) => x >= X0 && x < X1 && y >= Y0 && y < Y1;
}

/// <summary>The sizes of the baked textures; they match build-vessel-assets.py.</summary>
static class VesselArt
{
    public const string Folder = "Art/2DArt/Mods/atlasascendancy/Vessel/";
    public const int SmallCanvas = 144, LargeCanvas = 288;
    public const int Pad = 2, Columns = 8, Rows = 4, Frames = 32, FramesPerSecond = 15;
    public const int GlowLevels = 8, GlowSize = 128;
    /// <summary>The strength the glow is baked at: a full vessel at the top of its pulse.</summary>
    public const float GlowStrength = 1.36f;
    /// <summary>The glass sphere on the square canvas, as fractions of its side.</summary>
    public const float SphereX = 511.5f / 1024, SphereY = 542.5f / 1024, SphereRadius = 292.7075f / 1024;
    /// <summary>The height of the surface ellipse to its width.</summary>
    public const float Tilt = 0.1524522f;
    /// <summary>The surface sprite reaches past the ellipse: its half width, top and bottom in ellipse radii.</summary>
    public const float SurfaceHalf = 1.02f, SurfaceTop = 1.15f, SurfaceBottom = -2f;

    /// <summary>The texture set for a canvas drawn this many pixels wide.</summary>
    public static int Tier(float canvas) => canvas <= 160 ? SmallCanvas : LargeCanvas;

    public static int BodyCell(int tier) => tier == SmallCanvas ? 88 : 172;
    public static int SurfaceCellHeight(int tier) => tier == SmallCanvas ? 24 : 44;
    public static int GlowCell => GlowSize + 2 * Pad;

    public static (int Width, int Height) Size(VesselTexture texture, int tier) => texture switch
    {
        VesselTexture.Body => (Columns * BodyCell(tier), Rows * BodyCell(tier)),
        VesselTexture.Surface => (Columns * BodyCell(tier), Rows * SurfaceCellHeight(tier)),
        VesselTexture.Glow => (GlowLevels * GlowCell, GlowCell),
        _ => (tier, tier),
    };

    public static string Path(VesselTexture texture, int tier) => texture switch
    {
        VesselTexture.Back => $"{Folder}vessel_back_{tier}.png",
        VesselTexture.Body => $"{Folder}vessel_body_{tier}.png",
        VesselTexture.Surface => $"{Folder}vessel_surf_{tier}.png",
        VesselTexture.Top => $"{Folder}vessel_top_{tier}.png",
        _ => $"{Folder}vessel_glow.png",
    };
}

/// <summary>The level the vessel shows: it glides to a new value and drains evenly through a Feast.</summary>
sealed class VesselLevel
{
    public const double Glide = 0.3;

    double _from, _target, _since, _feastFrom, _feastSince, _feastSeconds;
    bool _any, _feast;

    public void Reset() => (_any, _feast) = (false, false);

    public void Set(int current, int max, bool feast, int feastSeconds, double now)
    {
        double level = max > 0 ? Math.Clamp((double)current / max, 0, 1) : 0;
        feast &= feastSeconds > 0;
        // A Feast said again keeps draining from where it is.
        double drainFrom = _any && _feast ? Target(now) : level;
        // The first value of an area is shown as it is.
        double from = _any ? At(now) : level;
        (_feast, _feastFrom, _feastSince, _feastSeconds) = (feast, drainFrom, now, feastSeconds);
        (_from, _target, _since, _any) = (from, level, now, true);
    }

    double Target(double now) =>
        _feast ? _feastFrom * Math.Clamp(1 - (now - _feastSince) / _feastSeconds, 0, 1) : _target;

    /// <summary>0..1.</summary>
    public double At(double now)
    {
        if (!_any) return 0;
        double k = Smooth((now - _since) / Glide);
        return _from + (Target(now) - _from) * k;
    }

    public static double Smooth(double x)
    {
        x = Math.Clamp(x, 0, 1);
        return x * x * (3 - 2 * x);
    }
}

/// <summary>Where the vessel is: over the mana globe. The HUD keeps its size relative to the screen height and is
/// anchored to the bottom right corner, so the numbers of 1600x900 scale with the height.</summary>
static class VesselLayout
{
    const float DesignHeight = 900, CentreFromRight = 1600 - 1487, BottomFromBottom = 900 - 722, DesignSize = 120;
    // The drawn vessel inside its 120 px canvas.
    const float Left = 17 / 120f, TopEdge = 7 / 120f, Right = 103 / 120f, Bottom = 118 / 120f;

    public static VesselRect Canvas(float width, float height)
    {
        float k = height / DesignHeight;
        float size = MathF.Round(DesignSize * k);
        float x = MathF.Round(width - CentreFromRight * k - size / 2);
        float y = MathF.Round(height - BottomFromBottom * k - Bottom * size);
        return new(x, y, x + size, y + size);
    }

    public static VesselRect Visible(in VesselRect canvas) => new(
        canvas.X0 + Left * canvas.Width, canvas.Y0 + TopEdge * canvas.Height,
        canvas.X0 + Right * canvas.Width, canvas.Y0 + Bottom * canvas.Height);
}

/// <summary>The quads of one picture of the vessel, back to front.</summary>
static class VesselScene
{
    public const int MaxQuads = 6;

    /// <summary>The height of the surface in sphere radii from the middle: a little liquid already shows, and the
    /// first 5 % grow out of the bottom point so nothing jumps at zero.</summary>
    public static double Height(double level) =>
        level >= 1 ? 1 : -1 + 2 * (0.07 * VesselLevel.Smooth(level / 0.05) + 0.93 * Math.Max(0, level));

    /// <summary>The glow strength: the contents light the cage more the fuller it is; a full one pulses.</summary>
    public static double Strength(double level, double seconds)
    {
        double full = VesselLevel.Smooth((level - 0.97) / 0.03);
        double pulse = 0.35 + 0.25 * Math.Sin(seconds * Math.Tau * VesselArt.FramesPerSecond / VesselArt.Frames * 2);
        return (0.30 + 0.55 * level) * (1 + full * pulse);
    }

    public static int Build(VesselQuad[] into, int tier, in VesselRect canvas, double level, double seconds)
    {
        level = Math.Clamp(level, 0, 1);
        int count = 0;
        into[count++] = Whole(VesselTexture.Back, canvas);
        if (level > 0)
        {
            int frame = (int)((long)(seconds * VesselArt.FramesPerSecond) % VesselArt.Frames);
            if (frame < 0) frame += VesselArt.Frames;
            int column = frame % VesselArt.Columns, row = frame / VesselArt.Columns;
            double h = Height(level);
            float diameter = 2 * VesselArt.SphereRadius * canvas.Width;
            float centre = canvas.X0 + VesselArt.SphereX * canvas.Width;
            float top = canvas.Y0 + VesselArt.SphereY * canvas.Height - diameter / 2;
            float cut = (float)((1 - h) / 2);                       // the surface, from the top of the sphere
            float surface = top + cut * diameter;
            float inTexture = 2 * VesselArt.SphereRadius * tier;    // the sphere's diameter in its cell
            int cell = VesselArt.BodyCell(tier);
            if (cut < 1)
            {
                var (w, height) = VesselArt.Size(VesselTexture.Body, tier);
                float u = column * cell + VesselArt.Pad, v = row * cell + VesselArt.Pad;
                into[count++] = new(VesselTexture.Body, centre - diameter / 2, surface, centre + diameter / 2,
                    top + diameter, u / w, (v + cut * inTexture) / height, (u + inTexture) / w, (v + inTexture) / height,
                    Abgr(1));
            }
            double radius = Math.Sqrt(Math.Max(0, 1 - h * h));      // of the surface, in sphere radii
            float half = (float)radius * diameter / 2;
            if (half >= 0.5f)
            {
                var (w, height) = VesselArt.Size(VesselTexture.Surface, tier);
                float u = column * cell + VesselArt.Pad, v = row * VesselArt.SurfaceCellHeight(tier) + VesselArt.Pad;
                float contentWidth = VesselArt.SurfaceHalf * inTexture;
                float contentHeight = (VesselArt.SurfaceTop - VesselArt.SurfaceBottom) * VesselArt.Tilt * inTexture / 2;
                // Its middle is darker the nearer the surface is to the top or the bottom of the ball.
                double shade = 0.5 + 0.5 * (0.34 + 0.66 * Math.Pow(radius, 0.55));
                into[count++] = new(VesselTexture.Surface,
                    centre - half * VesselArt.SurfaceHalf, surface - VesselArt.SurfaceTop * VesselArt.Tilt * half,
                    centre + half * VesselArt.SurfaceHalf, surface - VesselArt.SurfaceBottom * VesselArt.Tilt * half,
                    u / w, v / height, (u + contentWidth) / w, (v + contentHeight) / height, Abgr(1, shade));
            }
        }
        into[count++] = Whole(VesselTexture.Top, canvas);
        if (level > 0)
        {
            // Two neighbouring levels of the baked glow, cross-faded; the level 0 glow is empty.
            double alpha = Math.Min(1, Strength(level, seconds) / VesselArt.GlowStrength);
            double position = level * (VesselArt.GlowLevels - 1);
            int low = Math.Min((int)position, VesselArt.GlowLevels - 2);
            double upper = position - low;
            if (low > 0 && upper < 1) into[count++] = Glow(low, canvas, alpha * (1 - upper));
            if (upper > 0) into[count++] = Glow(low + 1, canvas, alpha * upper);
        }
        return count;
    }

    static VesselQuad Whole(VesselTexture texture, in VesselRect r) =>
        new(texture, r.X0, r.Y0, r.X1, r.Y1, 0, 0, 1, 1, Abgr(1));

    static VesselQuad Glow(int index, in VesselRect r, double alpha)
    {
        var (w, h) = VesselArt.Size(VesselTexture.Glow, VesselArt.SmallCanvas);
        float u = index * VesselArt.GlowCell + VesselArt.Pad;
        return new(VesselTexture.Glow, r.X0, r.Y0, r.X1, r.Y1, u / w, (float)VesselArt.Pad / h,
            (u + VesselArt.GlowSize) / w, (float)(VesselArt.Pad + VesselArt.GlowSize) / h, Abgr(alpha));
    }

    static uint Abgr(double alpha, double grey = 1)
    {
        uint a = (uint)Math.Round(Math.Clamp(alpha, 0, 1) * 255), g = (uint)Math.Round(Math.Clamp(grey, 0, 1) * 255);
        return a << 24 | g << 16 | g << 8 | g;
    }
}
