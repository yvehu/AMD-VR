using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using UnityEngine;
using UnityEngine.XR;

/// <summary>Headset-only fixation check. Unity target-to-gaze times include the participant's response.</summary>
internal sealed class AMDKitchenGazeCheck : IDisposable
{
    static readonly Vector2[] Offsets =
    {
        new(0,0), new(-10,8), new(10,-8), new(0,8), new(-10,-8),
        new(10,8), new(-10,0), new(10,0), new(0,-8),
    };
    const double TargetSeconds = 2.0;
    const double SteadyStart = 1.15;
    const double StableSeconds = .10;

    readonly AMDMaskController mask;
    readonly IGazeSource headset;
    readonly List<float> errors = new();
    Transform dot;
    Material material;
    StreamWriter csv;
    MaskMode previousMask;
    int targetIndex, frames, validFrames;
    double started, entryAt = -1, stableAt = -1;

    internal bool Active => csv != null;

    internal AMDKitchenGazeCheck(AMDMaskController mask)
    {
        this.mask = mask;
        headset = mask.gazeSource is AutoGazeSource auto ? auto.headset as IGazeSource : mask.gazeSource as IGazeSource;
    }

    internal bool Start(string folder, Material dotMaterial)
    {
        if (mask.xrCamera == null || headset == null || !XRSettings.isDeviceActive || string.IsNullOrEmpty(folder))
            return false;

        string session = DateTime.UtcNow.ToString("yyyyMMdd_HHmmss_fff", CultureInfo.InvariantCulture);
        string file = Path.Combine(folder, $"fixation_{session}.csv");
        try
        {
            csv = new StreamWriter(file);
            csv.WriteLine("target,horizontal_deg,vertical_deg,frames,valid_frames,steady_samples,mean_error_deg,median_error_deg,target_to_stable_gaze_ms");
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            csv?.Dispose();
            csv = null;
            Debug.LogWarning($"[AMDKitchen] Could not start fixation check: {error.Message}");
            return false;
        }

        previousMask = mask.mode;
        mask.mode = MaskMode.Off;
        var marker = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        marker.name = "Fixation check target";
        marker.GetComponent<Collider>().enabled = false;
        dot = marker.transform;
        dot.SetParent(mask.xrCamera.transform, false);
        dot.localScale = Vector3.one * .028f;
        material = new Material(dotMaterial);
        material.SetColor("_BaseColor", new Color(1f,.68f,.1f));
        marker.GetComponent<Renderer>().sharedMaterial = material;
        targetIndex = 0;
        ShowTarget();
        Debug.Log($"[AMDKitchen] Fixation check: follow the nine amber dots. Output: {file}");
        return true;
    }

    void ShowTarget()
    {
        Vector2 offset = Offsets[targetIndex] * Mathf.Deg2Rad;
        dot.localPosition = new Vector3(1.25f * Mathf.Tan(offset.x), 1.25f * Mathf.Tan(offset.y), 1.25f);
        started = Time.realtimeSinceStartupAsDouble;
        frames = validFrames = 0;
        entryAt = stableAt = -1;
        errors.Clear();
    }

    internal void Tick()
    {
        if (!Active)
            return;
        double time = Time.realtimeSinceStartupAsDouble - started;
        if (time >= TargetSeconds)
        {
            WriteTarget();
            targetIndex++;
            if (targetIndex >= Offsets.Length)
            {
                Debug.Log("[AMDKitchen] Fixation check complete.");
                Dispose();
            }
            else
                ShowTarget();
            return;
        }

        frames++;
        if (!headset.TryGetGaze(out Ray left, out Ray right, out bool perEye))
        {
            entryAt = -1;
            return;
        }
        validFrames++;
        Vector3 origin = perEye ? (left.origin + right.origin) * .5f : left.origin;
        Vector3 direction = perEye ? (left.direction + right.direction).normalized : left.direction;
        float angularError = Vector3.Angle(direction, dot.position - origin);
        if (time >= SteadyStart)
            errors.Add(angularError);

        if (angularError > 2.5f)
            entryAt = -1;
        else if (entryAt < 0)
            entryAt = time;
        else if (stableAt < 0 && time - entryAt >= StableSeconds)
            stableAt = entryAt;
    }

    void WriteTarget()
    {
        double sum = 0d;
        foreach (float value in errors) sum += value;
        string mean = errors.Count == 0 ? "" : (sum / errors.Count).ToString("F3", CultureInfo.InvariantCulture);
        errors.Sort();
        string median = errors.Count == 0 ? "" : ((errors[(errors.Count - 1) / 2] + errors[errors.Count / 2]) * .5f)
            .ToString("F3", CultureInfo.InvariantCulture);
        string time = stableAt < 0 ? "" : (stableAt * 1000).ToString("F1", CultureInfo.InvariantCulture);
        Vector2 offset = Offsets[targetIndex];
        csv.WriteLine(FormattableString.Invariant(
            $"{targetIndex+1},{offset.x},{offset.y},{frames},{validFrames},{errors.Count},{mean},{median},{time}"));
        csv.Flush();
    }

    public void Dispose()
    {
        if (!Active)
            return;
        csv.Dispose();
        csv = null;
        mask.mode = previousMask;
        if (dot != null) UnityEngine.Object.Destroy(dot.gameObject);
        if (material != null) UnityEngine.Object.Destroy(material);
    }
}
