using UnityEngine;
using UnityEngine.UI;
using NOVR.PatchHelper;

namespace NOVR.Patches.HUD;

public class MFDScreenPatch
{
    [PatchPostfix(typeof(MFDScreen), "Start")]
    private static void Start(MFDScreen __instance, bool ___isActive,
        GameObject ___displayPanel)
    {
        // VirtualMFD omits the formation screen from setup and close calls.
        if (!___isActive && ___displayPanel != null &&
            __instance.TryGetComponent<UnitGroupSelector>(out _) &&
            __instance.GetComponentInParent<VirtualMFD>() != null &&
            FlightHudPatch.HasVrDisplay())
        {
            ___displayPanel.SetActive(false);
            if (__instance.TryGetComponent<Image>(out var background))
                background.enabled = false;
        }
    }

    [PatchPrefix(typeof(MFDScreen), nameof(MFDScreen.Setup))]
    private static void Setup(MFDScreen __instance)
    {
        __instance.GetComponent<Image>().enabled = false;
    }
}