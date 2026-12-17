
using System.Collections.Generic;
using System.Text;

using NOVR.Patches.HUD;
using NOVR.VrUi;

using UnityEngine;
using UnityEngine.UI;

namespace NOVR.Patches.UI;

internal static class UiBoundsDiagnostics
{

    private static bool _hudCaptured;
    private static float? _hudReadyAt;


    internal static void CaptureHud(FlightHud hud)
    {
        if (!_hudCaptured && NOUIManager.I != null)
        {
            _hudReadyAt ??= Time.unscaledTime + 1f;
            if (Time.unscaledTime >= _hudReadyAt &&
                hud.gameObject.layer == (int)LayerHelper.GetVrUiLayer())
            {
                _hudCaptured = true;
                if (FlightHudPatch.HasVrDisplay())
                    LogHud(NOUIManager.I);
            }
        }
    }

    private static void LogHud(NOUIManager ui)
    {
        var log = new StringBuilder("[HudBounds] Left UI, viewport units");
        var paths = new HashSet<string>();
        var corners = new Vector3[4];
        var canvases = Object.FindObjectsByType<Canvas>(
            FindObjectsSortMode.None);
        foreach (var canvas in canvases)
        {
            var graphics = GraphicRegistry.GetGraphicsForCanvas(canvas);
            // Unity's IndexedSet throws from GetEnumerator in this build.
            for (var i = 0; i < graphics.Count; i++)
            {
                var graphic = graphics[i];
                if (graphic is Image or RawImage &&
                    graphic.isActiveAndEnabled && !graphic.canvasRenderer.cull)
                {
                    var layer = graphic.gameObject.layer;
                    if (layer == (int)LayerHelper.GetVrUiLayer())
                        Measure(graphic, ui.CockpitHudCamera);
                    if (layer == (int)LayerHelper.GetVrUiClippedHudLayer())
                        Measure(graphic, ui.ClippedHudCamera);
                }
            }
        }
        NOVRPlugin.LogSource.LogMessage(log.ToString());

        void Measure(Graphic graphic, Camera camera)
        {
            var rect = graphic.rectTransform;
            rect.GetWorldCorners(corners);
            var min = camera.WorldToViewportPoint(corners[0]);
            var max = camera.WorldToViewportPoint(corners[2]);
            var center = (min + max) * 0.5f;
            if (center.z > 0 && center.x < 0.5f &&
                (rect.TryGetComponent<Button>(out _) ||
                 Mathf.Abs(max.x - min.x) >= 0.01f))
            {
                var path = rect.name;
                for (var p = rect.parent; p != null; p = p.parent)
                    path = p.name + "/" + path;

                if (paths.Add(path))
                    log.AppendLine().Append(path).Append(' ')
                        .Append(min.ToString("F3")).Append("..")
                        .Append(max.ToString("F3"))
                        .Append(" color=").Append(graphic.color);
            }
        }
    }
}
