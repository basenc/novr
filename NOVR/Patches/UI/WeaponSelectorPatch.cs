using NOVR.PatchHelper;
using NOVR.Patches.HUD;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace NOVR.Patches.UI;

internal static class WeaponSelectorPatch
{
    [PatchPostfix(typeof(WeaponSelector), "ShowCargoButton")]
    private static void ShowCargoButton(Button ___cargoButton)
    {
        if (___cargoButton != null && ___cargoButton.gameObject.activeSelf &&
            !___cargoButton.TryGetComponent<CargoLayout>(out _) &&
            ___cargoButton.transform.parent.TryGetComponent<TMP_Dropdown>(out _) &&
            FlightHudPatch.HasVrDisplay())
        {
            ___cargoButton.gameObject.AddComponent<CargoLayout>();
        }
    }
}

internal sealed class CargoLayout : MonoBehaviour
{
    private TMP_Dropdown _dropdown = null!;
    private RectTransform _field = null!;
    private Vector2 _fieldMax;
    private Vector2 _listMax;
    private Vector2 _listOffset;
    private float _fontMin;
    private TextOverflowModes _overflow;

    private void Awake()
    {
        _field = (RectTransform)transform.parent;
        _dropdown = _field.GetComponent<TMP_Dropdown>();
        _fieldMax = _field.anchorMax;
        _listMax = _dropdown.template.anchorMax;
        _listOffset = _dropdown.template.offsetMax;
        _fontMin = _dropdown.captionText.fontSizeMin;
        _overflow = _dropdown.captionText.overflowMode;

        var caption = GetComponentInChildren<TMP_Text>(true);
        caption.fontSizeMax = caption.fontSize;
        caption.fontSizeMin = 10f;
        caption.enableAutoSizing = true;
        caption.overflowMode = TextOverflowModes.Ellipsis;
    }

    private void OnEnable()
    {
        // Both children use the half-width dropdown as their anchor space.
        var gap = -_field.sizeDelta.x;
        _field.anchorMax = new Vector2(0.5f, _fieldMax.y);
        var button = (RectTransform)transform;
        button.anchorMin = new Vector2(1f, 0f);
        button.anchorMax = new Vector2(2f, 1f);
        button.offsetMin = new Vector2(gap, 2f);
        button.offsetMax = new Vector2(gap, -2f);

        var list = _dropdown.template;
        list.anchorMax = new Vector2(2f, _listMax.y);
        list.offsetMax = _listOffset + Vector2.right * gap;
        _dropdown.captionText.fontSizeMin = 10f;
        _dropdown.captionText.overflowMode = TextOverflowModes.Ellipsis;
    }

    private void OnDisable()
    {
        // PopulateOptions can hide the button without ShowCargoButton.
        if (_dropdown != null)
        {
            _field.anchorMax = _fieldMax;
            var list = _dropdown.template;
            list.anchorMax = _listMax;
            list.offsetMax = _listOffset;
            _dropdown.captionText.fontSizeMin = _fontMin;
            _dropdown.captionText.overflowMode = _overflow;
        }
    }
}
