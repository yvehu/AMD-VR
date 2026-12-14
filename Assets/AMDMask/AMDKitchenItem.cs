using System;
using TMPro;
using UnityEngine;
using UnityEngine.XR;
using UnityEngine.XR.Interaction.Toolkit;
using UnityEngine.XR.Interaction.Toolkit.Interactables;
using UnityEngine.XR.Interaction.Toolkit.Interactors;

[RequireComponent(typeof(BoxCollider), typeof(Rigidbody))]
public sealed class AMDKitchenItem : XRGrabInteractable
{
    Rigidbody body;
    Pose shelfPose;
    float releasedAt = -1f;
    XRNode? selectingHand;

    public TMP_Text label { get; private set; }
    public BoxCollider target { get; private set; }
    public Ray? ReleaseAim { get; private set; }
    public Ray? HoldAim => isSelected ? GetAim(interactorsSelecting[0]) : null;
    public event Action<AMDKitchenItem> Released;

    protected override void Awake()
    {
        base.Awake();
        body = GetComponent<Rigidbody>();
        target = GetComponent<BoxCollider>();
        shelfPose = new Pose(transform.position, transform.rotation);
        body.isKinematic = true;
        body.useGravity = false;
        movementType = MovementType.Instantaneous;
        throwOnDetach = false;
        trackScale = false;
        useDynamicAttach = true;
        farAttachMode = UnityEngine.XR.Interaction.Toolkit.Attachment.InteractableFarAttachMode.Near;
    }

    public void SetLabel(TMP_Text text) => label = text;

    protected override void OnSelectEntered(SelectEnterEventArgs args)
    {
        base.OnSelectEntered(args);
        if (args.interactorObject is XRBaseInteractor hand && hand.handedness != InteractorHandedness.None)
            selectingHand = hand.handedness == InteractorHandedness.Left ? XRNode.LeftHand : XRNode.RightHand;
        releasedAt = -1f;
    }

    void LateUpdate()
    {
        if (!isSelected || !selectingHand.HasValue)
            return;

        InputDevice controller = InputDevices.GetDeviceAtXRNode(selectingHand.Value);
        bool hasGripButton = controller.TryGetFeatureValue(CommonUsages.gripButton, out bool gripButton);
        bool hasGripValue = controller.TryGetFeatureValue(CommonUsages.grip, out float grip);
        if (!hasGripButton && !hasGripValue)
            return;

        if (gripButton || grip > .18f)
            releasedAt = -1f;
        else if (releasedAt < 0f)
            releasedAt = Time.unscaledTime;
        else if (Time.unscaledTime - releasedAt > 0.08f)
            interactionManager.SelectExit(interactorsSelecting[0], (IXRSelectInteractable)this);
    }

    protected override void OnSelectExited(SelectExitEventArgs args)
    {
        ReleaseAim = GetAim(args.interactorObject);
        base.OnSelectExited(args);
        if (isSelected)
            return;

        releasedAt = -1f;
        if (args.isCanceled || Released == null)
            PutAt(shelfPose);
        else
            Released.Invoke(this);
    }

    static Ray? GetAim(IXRSelectInteractor interactor)
    {
        Transform aim = interactor switch
        {
            NearFarInteractor nearFar => nearFar.curveOrigin,
            XRRayInteractor ray => ray.rayOriginTransform,
            _ => null,
        };
        aim ??= interactor.transform;
        return aim != null ? new Ray(aim.position, aim.forward) : null;
    }

    public void PulseHand(float amplitude, float seconds)
    {
        if (selectingHand.HasValue)
            InputDevices.GetDeviceAtXRNode(selectingHand.Value).SendHapticImpulse(0, amplitude, seconds);
    }

    public void Restore()
    {
        if (isSelected && interactionManager != null)
            interactionManager.CancelInteractableSelection((IXRSelectInteractable)this);
        PutAt(shelfPose);
    }

    internal void SetShelfPosition(Vector3 basePosition)
    {
        shelfPose = new Pose(basePosition + Vector3.up * target.size.y * .5f, shelfPose.rotation);
        Restore();
    }

    public void PutAt(Pose pose)
    {
        transform.SetPositionAndRotation(pose.position, pose.rotation);
        body.position = pose.position;
        body.rotation = pose.rotation;
    }
}
