using UnityEngine;
using UnityEngine.XR;
using UnityEngine.XR.Interaction.Toolkit;
using UnityEngine.XR.Interaction.Toolkit.Interactables;
using UnityEngine.XR.Interaction.Toolkit.Interactors;

public sealed class DemoMedicineCarton : XRGrabInteractable
{
    [SerializeField] Transform readingCounter;

    Rigidbody body;
    BoxCollider cartonCollider;
    Pose trayPose;
    float gripReleasedAt = -1f;

    protected override void Awake()
    {
        base.Awake();
        body = GetComponent<Rigidbody>();
        cartonCollider = GetComponent<BoxCollider>();
        trayPose = new Pose(transform.position, transform.rotation);
    }

    void LateUpdate()
    {
        if (!isSelected || interactorsSelecting[0] is not XRBaseInteractor hand
            || hand.handedness == InteractorHandedness.None)
        {
            gripReleasedAt = -1f;
            return;
        }

        XRNode node = hand.handedness == InteractorHandedness.Left ? XRNode.LeftHand : XRNode.RightHand;
        var device = InputDevices.GetDeviceAtXRNode(node);
        // Some OpenXR controllers expose analog grip release even when the mapped select stays active.
        if (!device.TryGetFeatureValue(CommonUsages.grip, out float grip) || grip > 0.18f)
        {
            gripReleasedAt = -1f;
            return;
        }

        if (gripReleasedAt < 0f)
            gripReleasedAt = Time.unscaledTime;
        else if (Time.unscaledTime - gripReleasedAt >= 0.08f)
            interactionManager.SelectExit(hand, (IXRSelectInteractable)this);
    }

    protected override void OnSelectExited(SelectExitEventArgs args)
    {
        base.OnSelectExited(args);
        if (!isSelected)
            Place(args.isCanceled ? trayPose : GetReleasePose());
    }

    public void ResetToTray()
    {
        if (isSelected && interactionManager != null)
        {
            interactionManager.CancelInteractableSelection((IXRSelectInteractable)this);
            return;
        }

        Place(trayPose);
    }

    Pose GetReleasePose()
    {
        if (readingCounter == null)
            return trayPose;

        // The reading counter is a unit cube scaled to its world dimensions.
        Vector3 local = readingCounter.InverseTransformPoint(transform.position);
        Vector3 size = readingCounter.lossyScale;
        float aboveSurface = (local.y - 0.5f) * size.y;
        if (Mathf.Abs(local.x) > 0.38f || Mathf.Abs(local.z) > 0.5f
            || aboveSurface < -0.08f || aboveSurface > 0.36f)
            return trayPose;

        float edgeInset = (cartonCollider.size.z * 0.5f + 0.015f) / size.z;
        local.z = Mathf.Clamp(local.z, -0.5f + edgeInset, 0.5f - edgeInset);
        local.y = 0.5f;
        Vector3 position = readingCounter.TransformPoint(local);
        position.y += cartonCollider.size.y * 0.5f + 0.002f;
        return new Pose(position, readingCounter.rotation);
    }

    void Place(Pose pose)
    {
        gripReleasedAt = -1f;
        transform.SetPositionAndRotation(pose.position, pose.rotation);
        body.position = pose.position;
        body.rotation = pose.rotation;
    }
}
