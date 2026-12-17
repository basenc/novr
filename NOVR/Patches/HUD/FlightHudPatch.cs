using System.Collections.Generic;
using NOVR.PatchHelper;
using NOVR.Patches.UI;
using NOVR.VrUi.SpecialBehavior;
using NuclearOption.PhysicalHUD;
using UnityEngine;
using UnityEngine.XR;

namespace NOVR.Patches.HUD;

internal static class FlightHudPatch
{
    private const float HudDistance = 1000.0f;
    private const float VelocityVectorProjectionDistance = 1000.0f;

    internal static bool HasVrDisplay()
    {
        var displays = new List<XRDisplaySubsystem>();
        SubsystemManager.GetSubsystems(displays);
        return displays.Exists(static display => display.running);
    }

    [PatchPrefix(typeof(HUDModeManager), "Awake")]
    private static void Awake(ref HUDMode ___defaultMode)
    {
        // Select the canvas before the game creates its physical HUD provider.
        if (HasVrDisplay())
        {
            ___defaultMode = HUDMode.LegacyCanvas;
            NOVRPlugin.LogSource.LogMessage("[FlightHud] VR: LegacyCanvas");
        }
    }

    [PatchPostfix(typeof(FlightHud), "SetAircraft")]
    private static void SetAircraft(GameObject ___pixelVignette)
    {
        if (___pixelVignette != null && ___pixelVignette.activeSelf &&
            HasVrDisplay())
        {
            ___pixelVignette.SetActive(false);
            NOVRPlugin.LogSource.LogMessage("[FlightHud] VR: PixelVignette off");
        }
    }

    [PatchPostfix(typeof(CombatHUD), nameof(CombatHUD.RefreshSettings))]
    private static void RefreshSettings(GameObject ___topRightPanel)
    {
        // The stock HMD option only supplies indicators with Physical3D.
        var hud = SceneSingleton<FlightHud>.i;
        var center = hud != null ? hud.GetLegacyHUDCenter() : null;
        if (center != null && ___topRightPanel != null &&
            PlayerSettings.hudWeapons is 0 or 1 && HasVrDisplay())
        {
            NOVRFlightHudBehavior.PositionWeaponPanel(
                ___topRightPanel.transform, center);
            ___topRightPanel.SetActive(true);
        }
    }

    [PatchPostfix(typeof(FlightHud), "Update")]
    private static void Update(FlightHud __instance)
    {
        var velocityVector = __instance.velocityVector;
        var aircraft = __instance.CurrentAircraft;
        if (__instance.LegacyHUDVisible && aircraft != null)
            UiBoundsDiagnostics.CaptureHud(__instance);

        if (!__instance.LegacyHUDVisible || velocityVector == null ||
            !velocityVector.gameObject.activeSelf || aircraft == null)
            return;

        var cockpit = aircraft.cockpit;
        if (cockpit == null || cockpit.rb == null)
            return;

        var velocity = cockpit.rb.linearVelocity;

        var mainCamera = APIBus.MainCamera;
        var cockpitHudCamera = APIBus.CockpitHudCamera;
        if (mainCamera == null || cockpitHudCamera == null)
            return;

        var velocityWorldPosition = cockpit.transform.position +
            velocity * VelocityVectorProjectionDistance;
        var mainCameraLocalPosition = mainCamera.transform.InverseTransformPoint(velocityWorldPosition);
        if (mainCameraLocalPosition.z <= 0.0f)
        {
            velocityVector.enabled = false;
            return;
        }

        velocityVector.enabled = true;
        velocityVector.transform.position = cockpitHudCamera.transform.TransformPoint(mainCameraLocalPosition).normalized * HudDistance;
        velocityVector.transform.forward = cockpitHudCamera.transform.forward;
    }
}
