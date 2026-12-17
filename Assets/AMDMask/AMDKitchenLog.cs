using System;
using System.Globalization;
using System.IO;
using UnityEngine;

internal sealed class AMDKitchenLog : IDisposable
{
    StreamWriter trials, gaze, events;
    internal string DirectoryPath { get; private set; }

    internal AMDKitchenLog()
    {
        try
        {
            DirectoryPath = Path.Combine(Application.persistentDataPath, "logs");
            Directory.CreateDirectory(DirectoryPath);
            string session = DateTime.UtcNow.ToString("yyyyMMdd_HHmmss_fff", CultureInfo.InvariantCulture);
            trials = new StreamWriter(Path.Combine(DirectoryPath, $"session_{session}.csv"));
            events = new StreamWriter(Path.Combine(DirectoryPath, $"events_{session}.csv")) { AutoFlush = true };
            events.WriteLine("time_s,trial_id,event,value");
            gaze = new StreamWriter(Path.Combine(DirectoryPath, $"gaze_{session}.csv"));
            trials.WriteLine("trial_id,task,target,condition,input,expected_tablets,selected_tablets,layout_seed,help_activations,errors,start_s,end_s,duration_s,result,aid_in_view_tracked_s,aid_overlap_s,aid_out_of_view_s,occlusion_fraction,relocations,peak_magnification,core_diameter_deg,participant_id,aid_core_overlap_s,core_occlusion_fraction,magnifier_view,magnifier_opens,eyes,left_pattern,left_size_deg,left_bumpiness,left_shape,left_distortion,right_pattern,right_size_deg,right_bumpiness,right_shape,right_distortion");
            gaze.WriteLine("trial_id,time_s,origin_x,origin_y,origin_z,direction_x,direction_y,direction_z,hit");
            Debug.Log($"[AMDKitchen] Trial logs: {DirectoryPath}");
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            Debug.LogWarning($"[AMDKitchen] Could not open CSV logs: {error.Message}");
            Dispose();
        }
    }
    internal void Trial(string participant,int id,string task,string target,string condition,bool desktop,int expected,int selected,
        int seed,int activations,int errors,double start,double end,string result,double tracked,double overlap,double outside,int moves,int peakZoom,float coreDiameter,double coreOverlap,string magnifierView,int magnifierOpens,string eyes,string leftEye,string rightEye)
    {
        string Number(int value) => value > 0 ? value.ToString(CultureInfo.InvariantCulture) : "";
        string fraction = tracked > 0 ? (overlap/tracked).ToString("F4",CultureInfo.InvariantCulture) : "";
        string coreFraction = tracked > 0 ? (coreOverlap/tracked).ToString("F4",CultureInfo.InvariantCulture) : "";
        Write(() =>
        {
            trials?.WriteLine(FormattableString.Invariant(
                $"{id},{task},{Csv(target)},{condition},{(desktop ? "desktop" : "headset")},{Number(expected)},{Number(selected)},{seed},{activations},{errors},{start:F3},{end:F3},{end-start:F3},{result},{tracked:F3},{overlap:F3},{outside:F3},{fraction},{moves},{Number(peakZoom)},{coreDiameter},{Csv(participant)},{coreOverlap:F3},{coreFraction},{magnifierView},{magnifierOpens},{eyes},{leftEye},{rightEye}"));
            trials?.Flush();
            gaze?.Flush();
        });
    }

    internal void SizeChange(int id, double time, string eye, float size)
        => Write(() => events?.WriteLine(FormattableString.Invariant($"{time:F3},{id},size_{eye}_deg,{size:0.#}")));

    internal void Gaze(int id, double time, Ray ray, string hit)
    {
        if (gaze == null)
            return;
        Vector3 p = ray.origin, d = ray.direction;
        Write(() => gaze?.WriteLine(FormattableString.Invariant(
            $"{id},{time:F3},{p.x:F4},{p.y:F4},{p.z:F4},{d.x:F4},{d.y:F4},{d.z:F4},{Csv(hit)}")));
    }

    static string Meters(float value) => float.IsNaN(value) ? "" : value.ToString("F3", CultureInfo.InvariantCulture);

    static string Csv(string value) => "\"" + (value ?? "").Replace("\"", "\"\"") + "\"";

    void Write(Action action)
    {
        try { action(); }
        catch (IOException error)
        {
            Debug.LogWarning($"[AMDKitchen] CSV logging stopped: {error.Message}");
            Dispose();
        }
    }

    public void Dispose()
    {
        try { trials?.Dispose(); } catch (IOException) { }
        try { events?.Dispose(); } catch (IOException) { }
        events = null;
        try { gaze?.Dispose(); } catch (IOException) { }
        trials = null;
        gaze = null;
    }
}
