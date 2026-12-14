using System;
using System.Globalization;
using System.IO;
using UnityEngine;

internal sealed class AMDKitchenLog : IDisposable
{
    StreamWriter trials, gaze;
    internal string DirectoryPath { get; private set; }

    internal AMDKitchenLog()
    {
        try
        {
            DirectoryPath = Path.Combine(Application.persistentDataPath, "logs");
            Directory.CreateDirectory(DirectoryPath);
            string session = DateTime.UtcNow.ToString("yyyyMMdd_HHmmss_fff", CultureInfo.InvariantCulture);
            trials = new StreamWriter(Path.Combine(DirectoryPath, $"session_{session}.csv"));
            gaze = new StreamWriter(Path.Combine(DirectoryPath, $"gaze_{session}.csv"));
            trials.WriteLine("trial_id,station,task,condition,severity,aids_enabled,placement,automatic_hints,session_seed,layout_seed,reading_form,shelf_slot,aid_activations,automatic_hint_requests,start_s,end_s,duration_s,errors,result,last_correct_row,panel_gaze_source,panel_tracked_s,panel_occluded_s,panel_out_of_view_s,panel_relocations");
            gaze.WriteLine("trial_id,time_s,origin_x,origin_y,origin_z,direction_x,direction_y,direction_z,hit");
            Debug.Log($"[AMDKitchen] Trial logs: {DirectoryPath}");
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            Debug.LogWarning($"[AMDKitchen] Could not open CSV logs: {error.Message}");
            Dispose();
        }
    }

    internal void Trial(int id, string station, string task, string condition, string severity, string aids,
        string placement, bool autoEnabled, int sessionSeed, string layoutSeed, int readingForm, int shelfSlot, int activations, int automaticHints, double start, double end, int errors, string result, int row,
        string panelSource, double tracked, double occluded, double outOfView, int relocations)
    {
        Write(() =>
        {
            trials?.WriteLine(FormattableString.Invariant(
                $"{id},{station},{Csv(task)},{condition},{severity},{Csv(aids)},{placement},{(autoEnabled ? 1 : 0)},{sessionSeed},{layoutSeed},{(readingForm > 0 ? readingForm.ToString(CultureInfo.InvariantCulture) : "")},{(shelfSlot > 0 ? shelfSlot.ToString(CultureInfo.InvariantCulture) : "")},{activations},{automaticHints},{start:F3},{end:F3},{end-start:F3},{errors},{result},{(row >= 0 ? row.ToString(CultureInfo.InvariantCulture) : "")},{panelSource},{tracked:F3},{occluded:F3},{outOfView:F3},{relocations}"));
            trials?.Flush();
            gaze?.Flush();
        });
    }

    internal void Gaze(int id, double time, Ray ray, string hit)
    {
        if (gaze == null)
            return;
        Vector3 p = ray.origin, d = ray.direction;
        Write(() => gaze?.WriteLine(FormattableString.Invariant(
            $"{id},{time:F3},{p.x:F4},{p.y:F4},{p.z:F4},{d.x:F4},{d.y:F4},{d.z:F4},{Csv(hit)}")));
    }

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
        try { gaze?.Dispose(); } catch (IOException) { }
        trials = null;
        gaze = null;
    }
}
