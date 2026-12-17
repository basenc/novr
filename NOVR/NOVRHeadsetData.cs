using NOVR.UnityTypesHelper;
using UnityEngine;
using UnityEngine.XR;

namespace NOVR;

[DefaultExecutionOrder(-100)]
public class NOVRHeadsetData : NOVRBehaviour
{
    private static bool _hasCenter;
    private static Vector3 _trackingOffset;

    public static Vector3 TranslationAnchor { get; private set; }
    public static Vector3 Translation { get; private set; }
    public static Vector3 TranslationCalibrationOffset => _trackingOffset + new Vector3(
        ModConfiguration.Instance.CockpitHeadRightOffset.Value, 0f,
        ModConfiguration.Instance.CockpitHeadForwardOffset.Value);
    public static Vector3 TranslationError => Translation - TranslationCalibrationOffset - TranslationAnchor;

    public static Quaternion Rotation { get; private set; }
    public static Quaternion RotationCalibrationOffset { get; private set; } = Quaternion.identity;
    public static Quaternion RotationError => Quaternion.Inverse(RotationCalibrationOffset) * Rotation;

    public static void SetAnchor(Vector3 anchor)
    {
        TranslationAnchor = anchor;
    }

    internal static bool TryRecenter()
    {
        const InputTrackingState required =
            InputTrackingState.Position | InputTrackingState.Rotation;

        if (TryGetHeadDevice(out var device) &&
            (!device.TryGetFeatureValue(CommonUsages.isTracked, out var tracked) || tracked) &&
            (!device.TryGetFeatureValue(CommonUsages.trackingState, out var state) ||
             (state & required) == required) &&
            device.TryGetFeatureValue(CommonUsages.devicePosition, out var position) &&
            device.TryGetFeatureValue(CommonUsages.deviceRotation, out var rotation) &&
            position.sqrMagnitude < float.PositiveInfinity &&
            Quaternion.Dot(rotation, rotation) is > 0f and < float.PositiveInfinity)
        {
            _trackingOffset = -position;
            SetRotationOffset(rotation, CalibrationAxes.Yaw, false);
            _hasCenter = true;
            return true;
        }

        return false;
    }

    public static void CalibrateTranslation(
        CalibrationAxes calibrationAxes = CalibrationAxes.All,
        bool overrideExistingInNonCalibratedAxes = false)
    {
        var error = -GetHeadPosition();
        var previous = overrideExistingInNonCalibratedAxes
            ? _trackingOffset : Vector3.zero;
        _trackingOffset = new Vector3(
            (calibrationAxes & CalibrationAxes.X) != 0 ? error.x : previous.x,
            (calibrationAxes & CalibrationAxes.Y) != 0 ? error.y : previous.y,
            (calibrationAxes & CalibrationAxes.Z) != 0 ? error.z : previous.z);
    }

    public static void CalibrateRotation(
        CalibrationAxes calibrationAxes = CalibrationAxes.Yaw,
        bool overrideExistingInNonCalibratedAxes = false) =>
        SetRotationOffset(GetHeadRotation(), calibrationAxes,
            overrideExistingInNonCalibratedAxes);

    private static void SetRotationOffset(Quaternion currentRotation,
        CalibrationAxes calibrationAxes, bool overrideExistingInNonCalibratedAxes)
    {
        var currentEuler = currentRotation.eulerAngles;
        Vector3 currentError = new(
            -Mathf.DeltaAngle(0f, currentEuler.x),
            -Mathf.DeltaAngle(0f, currentEuler.y),
            -Mathf.DeltaAngle(0f, currentEuler.z)
        );

        bool ov = overrideExistingInNonCalibratedAxes;
        RotationCalibrationOffset = Quaternion.Euler(
            (calibrationAxes & CalibrationAxes.X) != 0 ? currentError.x : ov ? RotationCalibrationOffset.eulerAngles.x : 0,
            (calibrationAxes & CalibrationAxes.Y) != 0 ? currentError.y : ov ? RotationCalibrationOffset.eulerAngles.y : 0,
            (calibrationAxes & CalibrationAxes.Z) != 0 ? currentError.z : ov ? RotationCalibrationOffset.eulerAngles.z : 0
        );
    }

    protected override void Awake()
    {
        base.Awake();
        DisableCameraAutoTracking();
    }

    private void DisableCameraAutoTracking()
    {
        var camera = GetComponent<Camera>();
        if (!camera) return;

        var cameraTrackingDisablingMethod = UuvrXrDevice.XrDeviceType?.GetMethod("DisableAutoXRCameraTracking");

        if (cameraTrackingDisablingMethod != null)
        {
            cameraTrackingDisablingMethod.Invoke(null, new object[] { camera, true });
        }
        else
        {
            // TODO: use alternative method for disabling tracking.
            Debug.LogWarning("Failed to find DisableAutoXRCameraTracking method. Using SetStereoViewMatrix, which also prevents Unity from auto-tracking cameras, but can cause other issues.");
            // TODO: this crashes some games? Example Monster Girl Island. Although that game already comes with VR stuff, dunno if could affect.
            // camera.SetStereoViewMatrix(Camera.StereoscopicEye.Left, camera.worldToCameraMatrix);
            // camera.SetStereoViewMatrix(Camera.StereoscopicEye.Right, camera.worldToCameraMatrix);
        }
    }

    protected override void OnBeforeRender()
    {
        base.OnBeforeRender();
        UpdateTransform();
    }

    private void Update()
    {
        UpdateTransform();
    }

    private void LateUpdate()
    {
        UpdateTransform();
    }

    private void UpdateTransform()
    {
        // Aircraft changes and tracking recovery must keep the session center.
        if (!_hasCenter)
            TryRecenter();

        Translation = TranslationAnchor + TranslationCalibrationOffset + GetHeadPosition();
        Rotation = RotationCalibrationOffset * GetHeadRotation();
    }

    private static Vector3 GetHeadPosition()
    {
        if (TryGetHeadDevice(out var device) &&
            device.TryGetFeatureValue(CommonUsages.devicePosition, out var position))
        {
            return position;
        }

#pragma warning disable CS0618
        return InputTracking.GetLocalPosition(XRNode.Head);
#pragma warning restore CS0618
    }

    private static Quaternion GetHeadRotation()
    {
        if (TryGetHeadDevice(out var device) &&
            device.TryGetFeatureValue(CommonUsages.deviceRotation, out var rotation))
        {
            return rotation;
        }

#pragma warning disable CS0618
        return InputTracking.GetLocalRotation(XRNode.Head);
#pragma warning restore CS0618
    }

    private static bool TryGetHeadDevice(out InputDevice device)
    {
        device = InputDevices.GetDeviceAtXRNode(XRNode.Head);
        if (device.isValid)
        {
            return true;
        }

        device = InputDevices.GetDeviceAtXRNode(XRNode.CenterEye);
        return device.isValid;
    }
}
