using UnityEngine;

namespace AugmentedFPS.Core
{
    /// <summary>
    /// Single source of truth for the Tactical Killhouse palette.
    /// Style: Clean tactical CQB killhouse with matte concrete/steel, high-contrast faction paint,
    /// glowing amber tracers, and crisp industrial lighting.
    /// </summary>
    public static class GamePalette
    {
        public static readonly Color Floor = Hex("#343A42");
        public static readonly Color FloorLane = Hex("#2B3139");
        public static readonly Color Wall = Hex("#242930");
        public static readonly Color CoverPrimary = Hex("#4E5866");
        public static readonly Color CoverTrim = Hex("#7A8694");
        public static readonly Color RicochetPlate = Hex("#3B4759");
        public static readonly Color PlayerTeam = Hex("#29B6F6");
        public static readonly Color EnemyTeam = Hex("#FF4B3E");
        public static readonly Color Accent = Hex("#FFB300");
        public static readonly Color AccentBright = Hex("#FFE066");
        public static readonly Color Shadow = Hex("#14181F");
        public static readonly Color PanelBg = new Color(0.08f, 0.10f, 0.13f, 0.92f);
        public static readonly Color CardBg = new Color(0.14f, 0.17f, 0.22f, 0.96f);
        public static readonly Color CardHover = new Color(0.20f, 0.25f, 0.32f, 0.98f);
        public static readonly Color TextLight = Hex("#EEF2F7");
        public static readonly Color TextMuted = Hex("#9AA6B8");
        public static readonly Color HealthGood = Hex("#2EE59D");
        public static readonly Color KeyLight = Hex("#DCE8F8");
        public static readonly Color AmbientSky = Hex("#52647A");
        public static readonly Color AmbientEquator = Hex("#333B46");
        public static readonly Color AmbientGround = Hex("#1E1A18");
        public static readonly Color FogColor = Hex("#1C222B");
        public static readonly Color GunMetalDark = Hex("#1F2329");
        public static readonly Color GunMetalMid = Hex("#3A414C");
        public static readonly Color GunPolymer = Hex("#2A2F36");

        public static Color Hex(string hex)
        {
            if (ColorUtility.TryParseHtmlString(hex, out Color c))
                return c;
            return Color.magenta;
        }

        public static Shader FindSafeShader(string preferred)
        {
            Shader s = !string.IsNullOrEmpty(preferred) ? Shader.Find(preferred) : null;
            if (s != null) return s;
            s = Shader.Find("Sprites/Default");
            if (s != null) return s;
            s = Shader.Find("UI/Default");
            if (s != null) return s;
            s = Shader.Find("Standard");
            if (s != null) return s;
            return Shader.Find("Hidden/InternalErrorShader");
        }

        public static Material CreateStandardMaterial(string name, Color color, float metallic = 0.1f, float smoothness = 0.35f, Color? emission = null)
        {
            Shader shader = FindSafeShader("Standard");
            Material mat = new Material(shader)
            {
                name = name,
                color = color
            };
            mat.SetFloat("_Metallic", metallic);
            mat.SetFloat("_Glossiness", smoothness);
            if (emission.HasValue)
            {
                mat.EnableKeyword("_EMISSION");
                mat.SetColor("_EmissionColor", emission.Value);
            }
            return mat;
        }
    }
}
