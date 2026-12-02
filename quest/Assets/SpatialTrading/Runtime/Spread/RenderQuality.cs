using UnityEngine;
using UnityEngine.XR;

namespace SpatialTrading.Spread
{
    /// <summary>
    /// Eye-buffer quality for a text-heavy spread, applied once at startup on the device. The Android quality level
    /// ("Medium") has MSAA off, and the runtime's recommended eye buffer is below Quest 3's 2064 × 2208 panel, so small
    /// Korean text blurred and panel edges and chart lines shimmered on the headset (2026-11-15). A one-off device test
    /// with the eye buffer at panel resolution and no foveation looked better to the wearer.
    /// </summary>
    public static class RenderQuality
    {
        public const int Msaa = 4;
        /// <summary>Multiplies the runtime's recommended eye-buffer size, bringing it near the panel's own resolution.</summary>
        public const float EyeTextureScale = 1.25f;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Apply()
        {
            if (Application.isEditor) return; // the editor and the simulator keep their own settings
            QualitySettings.antiAliasing = Msaa;
            XRSettings.eyeTextureResolutionScale = EyeTextureScale;
        }
    }
}
