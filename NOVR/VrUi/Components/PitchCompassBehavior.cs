using System.Reflection;
using HarmonyLib;
using UnityEngine;
using UnityEngine.UI;

namespace NOVR.VrUi.SpecialBehavior;

public class PitchCompassBehavior : MonoBehaviour
{
    private const int FullPitchStepCount = 36;

    private const float PitchRangeDegrees = 180f;
    private const float PitchStepDegrees = PitchRangeDegrees / FullPitchStepCount;
    private const string SliceRootName = "NOVR_PitchCompassSlices";

    private static readonly FieldInfo PitchCompassField = AccessTools.Field(typeof(FlightHud), "pitchCompass");


    private RawImage _sourcePitchCompass;
    private RectTransform _sliceRoot;
    private Material _depthTestedMaterial;
    private float _fullTextureDisplayHeight;
    private FlightHud _flightHud;

    private void Awake()
    {
        _flightHud = GetComponent<FlightHud>();
    }

    private void LateUpdate()
    {
        var aircraft = _flightHud.CurrentAircraft;
        var cockpit = aircraft != null ? aircraft.cockpit : null;
        var visible = _flightHud.LegacyHUDVisible && cockpit != null;
        if (visible && _sliceRoot == null)
            BuildSlices();

        // The slice canvas lives outside the game's pitchCompassCenter.
        if (_sliceRoot != null && _sliceRoot.gameObject.activeSelf != visible)
            _sliceRoot.gameObject.SetActive(visible);

        if (visible && _sliceRoot != null && cockpit != null)
        {
            _sourcePitchCompass.enabled = false;
            _sliceRoot.position = Vector3.zero;
            _sliceRoot.rotation = LadderRotation(cockpit.transform.rotation);
        }
    }

    private static Quaternion LadderRotation(Quaternion rotation)
    {
        var inverseCockpitRotation = Quaternion.Inverse(rotation);
        var targetUp = inverseCockpitRotation * Vector3.up;
        var planeReference = Vector3.forward;
        
        var targetRight = Vector3.Cross(targetUp, planeReference).normalized;
        var targetForward = Vector3.Cross(targetUp, targetRight).normalized;
        
        return Quaternion.LookRotation(targetForward, targetUp);
    }

    private void BuildSlices()
    {
        var source = PitchCompassField.GetValue(_flightHud) as RawImage;
        if (source == null || source.texture == null)
        {
            enabled = false;
            Debug.LogWarning("[NOVR] Missing pitch ladder image or texture");
            return;
        }

        _sourcePitchCompass = source;
        var sourceTexture = source.texture;
        var sourceRectTransform = source.rectTransform;
        _fullTextureDisplayHeight = sourceRectTransform.rect.height / _sourcePitchCompass.uvRect.height;
        _sliceRoot = CreateSliceRoot(sourceRectTransform);

        for (var sliceIndex = 0; sliceIndex < FullPitchStepCount; sliceIndex++)
        {
            var slice = CreateSliceImage(sourceTexture, sliceIndex);
            
            var pitchDegrees = 90f - sliceIndex * PitchStepDegrees;
            var oppositePitchDegrees = pitchDegrees + 180;
            var opposite = Instantiate(slice);
            
            slice.transform.Rotate(Vector3.right, pitchDegrees);
            slice.transform.Rotate(Vector3.forward, 180, Space.Self);
            slice.transform.position = slice.transform.forward * 1000f;
            
            opposite.transform.Rotate(Vector3.right, oppositePitchDegrees);
            opposite.transform.Rotate(Vector3.forward, 180, Space.Self);
            opposite.transform.position = opposite.transform.forward * 1000f;
            
            slice.transform.SetParent(_sliceRoot, true);
            opposite.transform.SetParent(_sliceRoot, true);

            slice.transform.localScale = new Vector3(0.8f, 0.8f, 0.8f);
            opposite.transform.localScale = new Vector3(0.8f, 0.8f, 0.8f);
        }
        
        // The slices live on their own layer so only the depth-testing ClippedHudCamera
        // renders them: cockpit geometry occludes them, leaving the ladder visible only
        // through the windscreen.
        LayerHelper.SetLayerRecursive(_sliceRoot, LayerHelper.GetVrUiClippedHudLayer());

        Debug.Log($"{nameof(PitchCompassBehavior)}: Built VR pitch ladder");
    }


    private RectTransform CreateSliceRoot(RectTransform sourceRectTransform)
    {
        var existing = _flightHud.transform.Find(SliceRootName);
        if (existing != null)
        {
            Destroy(existing.gameObject);
        }

        // The nested Canvas makes the slices a separate render batch culled by the slice
        // root's own layer, instead of the parent FlightHud canvas layer.
        var root = new GameObject(SliceRootName, typeof(RectTransform), typeof(Canvas)).GetComponent<RectTransform>();

        root.SetParent(_flightHud.transform, false);
        root.anchorMin = sourceRectTransform.anchorMin;
        root.anchorMax = sourceRectTransform.anchorMax;
        root.pivot = sourceRectTransform.pivot;
        root.anchoredPosition = sourceRectTransform.anchoredPosition;
        root.sizeDelta = new Vector2(sourceRectTransform.rect.width, _fullTextureDisplayHeight);
        root.localScale = sourceRectTransform.localScale;
        root.localRotation = sourceRectTransform.localRotation;
        root.SetSiblingIndex(sourceRectTransform.GetSiblingIndex() + 1);
        root.position = Vector3.zero;
        return root;
    }

    private GameObject CreateSliceImage(Texture sourceTexture, int sliceIndex)
    {
        if (sliceIndex == 0)
        {
            return CreateWrappedEndCapSliceImage(sourceTexture);
        }

        var normalizedPitchCenter = sliceIndex / (float)FullPitchStepCount;
        var normalizedSliceHeight = 1f / FullPitchStepCount;
        var normalizedSliceCenter = Mathf.Lerp(1f, 0f, normalizedPitchCenter);
        var normalizedSliceBottom = Mathf.Clamp01(normalizedSliceCenter - normalizedSliceHeight * 0.5f);
        var pitchDegrees = 90f - sliceIndex * PitchStepDegrees;

        var sliceObject = new GameObject($"PitchCompassSlice_{pitchDegrees:+00;-00;000}", typeof(RectTransform), typeof(RawImage));
        var sliceTransform = sliceObject.GetComponent<RectTransform>();
        sliceTransform.SetParent(_sliceRoot, false);
        sliceTransform.anchorMin = new Vector2(0.5f, 0f);
        sliceTransform.anchorMax = new Vector2(0.5f, 0f);
        sliceTransform.pivot = new Vector2(0.5f, 0.5f);
        sliceTransform.anchoredPosition = new Vector2(0f, normalizedSliceBottom * _fullTextureDisplayHeight);
        sliceTransform.sizeDelta = new Vector2(_sourcePitchCompass.rectTransform.rect.width, normalizedSliceHeight * _fullTextureDisplayHeight);

        var sliceImage = sliceObject.GetComponent<RawImage>();
        sliceImage.texture = sourceTexture;
        sliceImage.color = _sourcePitchCompass.color;
        sliceImage.material = GetDepthTestedMaterial();
        sliceImage.raycastTarget = false;
        sliceImage.uvRect = new Rect(0f, normalizedSliceBottom, 1f, normalizedSliceHeight);
        return sliceObject;
 
    } 

    private GameObject CreateWrappedEndCapSliceImage(Texture sourceTexture)
    {
        const int sliceIndex = 0;
        var normalizedSliceHeight = 1f / FullPitchStepCount;
        var normalizedHalfHeight = normalizedSliceHeight * 0.5f;
        var pitchDegrees = 90f - sliceIndex * PitchStepDegrees;

        var sliceObject = new GameObject($"PitchCompassSlice_{pitchDegrees:+00;-00;000}_Wrapped", typeof(RectTransform));
        var sliceTransform = sliceObject.GetComponent<RectTransform>();
        sliceTransform.SetParent(_sliceRoot, false);
        sliceTransform.anchorMin = new Vector2(0.5f, 0f);
        sliceTransform.anchorMax = new Vector2(0.5f, 0f);
        sliceTransform.pivot = new Vector2(0.5f, 0.5f);
        sliceTransform.anchoredPosition = Vector2.zero;
        sliceTransform.sizeDelta = new Vector2(_sourcePitchCompass.rectTransform.rect.width, normalizedSliceHeight * _fullTextureDisplayHeight);

        CreateWrappedEndCapHalf(sourceTexture, sliceTransform, "Top", 0f, 1f - normalizedHalfHeight, normalizedHalfHeight);
        CreateWrappedEndCapHalf(sourceTexture, sliceTransform, "Bottom", normalizedHalfHeight, 0f, normalizedHalfHeight);

        return sliceObject;
    }

    private void CreateWrappedEndCapHalf(
        Texture sourceTexture,
        RectTransform parent,
        string nameSuffix,
        float normalizedLocalBottom,
        float normalizedUvBottom,
        float normalizedHalfHeight)
    {
        var halfObject = new GameObject($"PitchCompassSlice_Wrapped_{nameSuffix}", typeof(RectTransform), typeof(RawImage));
        var halfTransform = halfObject.GetComponent<RectTransform>();
        halfTransform.SetParent(parent, false);
        halfTransform.anchorMin = new Vector2(0f, 0f);
        halfTransform.anchorMax = new Vector2(1f, 0f);
        halfTransform.pivot = new Vector2(0.5f, 0f);
        halfTransform.anchoredPosition = new Vector2(0f, normalizedLocalBottom * _fullTextureDisplayHeight);
        halfTransform.sizeDelta = new Vector2(0f, normalizedHalfHeight * _fullTextureDisplayHeight);

        var halfImage = halfObject.GetComponent<RawImage>();
        halfImage.texture = sourceTexture;
        halfImage.color = _sourcePitchCompass.color;
        halfImage.material = GetDepthTestedMaterial();
        halfImage.raycastTarget = false;
        halfImage.uvRect = new Rect(0f, normalizedUvBottom, 1f, normalizedHalfHeight);
    }

    // Sprites/Default declares no ZTest state, so it depth-tests with the LEqual default,
    // unlike the game's HUD shader which renders with ZTest Always.
    private Material GetDepthTestedMaterial()
    {
        if (_depthTestedMaterial != null)
        {
            return _depthTestedMaterial;
        }

        var shader = Shader.Find("Sprites/Default");
        if (shader == null)
        {
            Debug.LogWarning($"{nameof(PitchCompassBehavior)}: Sprites/Default not found, cockpit geometry will not occlude the pitch compass");
            return _sourcePitchCompass.material;
        }

        _depthTestedMaterial = new Material(shader) { name = "NOVR_PitchCompass_DepthTested" };
        return _depthTestedMaterial;
    }

    private void OnDestroy()
    {
        if (_depthTestedMaterial != null)
        {
            Destroy(_depthTestedMaterial);
        }
    }
}
