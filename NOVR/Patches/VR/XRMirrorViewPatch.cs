using System.Reflection;
using HarmonyLib;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.XR;

namespace NOVR.Patches.VR;

[HarmonyPatch]
internal static class XRMirrorViewPatch
{
    private static MethodBase TargetMethod() => AccessTools.Method(
        "UnityEngine.Experimental.Rendering.XRMirrorView:RenderMirrorView");

    [HarmonyPrefix]
    private static bool Prefix(
        [HarmonyArgument(0)] CommandBuffer cmd,
        [HarmonyArgument(1)] Camera camera,
        [HarmonyArgument(2)] Material material,
        [HarmonyArgument(3)] XRDisplaySubsystem display)
    {
        // Unity still queues a draw when the game's build lacks the XR shader.
        if (camera.cameraType == CameraType.Game && camera.targetTexture == null &&
            material != null && !material.shader.isSupported &&
            display != null && display.running &&
            display.GetMirrorViewBlitDesc(null, out var view,
                display.GetPreferredMirrorBlitMode()) &&
            !view.nativeBlitAvailable && view.blitParamsCount == 1)
        {
            view.GetBlitParameter(0, out var eye);
            if (eye.srcTex != null && eye.srcTex.dimension == TextureDimension.Tex2D &&
                eye.destRect == new Rect(0f, 0f, 1f, 1f))
            {
                var scale = eye.srcRect.size;
                var offset = eye.srcRect.position;
                if (SystemInfo.graphicsUVStartsAtTop)
                {
                    // Flip within the eye crop, not the full texture.
                    offset.y += scale.y;
                    scale.y = -scale.y;
                }

                cmd.Blit(eye.srcTex, BuiltinRenderTextureType.CameraTarget,
                    scale, offset);
                return false;
            }
        }

        return true;
    }
}
