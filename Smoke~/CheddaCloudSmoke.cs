// CheddaCloudSmoke.cs
// Live check of cloud saves against the real CheddaBoards API.
//
// This folder ends in "~", so Unity ignores it. To run the check:
//   1. Copy this file into your project's Assets folder.
//   2. Add the CheddaCloudSmoke component to any GameObject in a scene.
//   3. If your game doesn't already call SetApiKey(), paste a key into the
//      component's Api Key field.
//   4. Press Play and read the Console. If nobody is signed in it prints a
//      link and a code: sign in with Google or Apple there and it carries on.
//
// It writes to and DELETES one slot (default 2) of the signed-in account, so
// use a test account. It takes about 15 seconds because it waits out the
// game's gap between writes.

using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using CheddaTech;

public class CheddaCloudSmoke : MonoBehaviour
{
    [Tooltip("Leave empty if your game already calls SetApiKey().")]
    public string apiKey = "";
    [Tooltip("Slot the check writes to and deletes.")]
    public int slot = 2;

    private int _pass, _fail;
    private string _event = "";
    private string _reason = "";
    private string _data;
    private Dictionary<string, object> _meta = new Dictionary<string, object>();
    private int _listed = -1;

    private IEnumerator Start()
    {
        var cb = CheddaBoards.Instance;
        if (!string.IsNullOrEmpty(apiKey)) cb.SetApiKey(apiKey);

        cb.OnCloudSaved += (s, meta) => { _meta = meta; _event = "saved"; };
        cb.OnCloudLoaded += (s, data, meta) => { _data = data; _meta = meta; _event = "loaded"; };
        cb.OnCloudSavesListed += (saves, limits) => { _listed = saves.Count; _event = "listed"; };
        cb.OnCloudSaveDeleted += s => { _event = "deleted"; };
        cb.OnCloudConflict += (s, local, cloud) => { _event = "conflict"; };
        cb.OnCloudSaveFailed += (s, why) => { _reason = why; _event = "failed"; };
        cb.OnCloudLoadFailed += (s, why) => { _reason = why; _event = "failed"; };
        cb.OnDeviceCodeReceived += (code, url, qr) => Say($"Sign in: open {url} and enter {code}");

        yield return null;
        yield return null;
        Say($"CheddaBoards SDK v{CheddaBoards.VERSION}, game '{cb.gameId}'");

        if (!cb.HasAccount())
        {
            Say("Nobody is signed in. Cloud saves need a linked account, starting sign-in...");
            cb.LoginWithDeviceCode();
            float until = Time.realtimeSinceStartup + 300f;
            while (!cb.HasAccount() && Time.realtimeSinceStartup < until) yield return null;
            if (!cb.HasAccount()) { Say("Gave up waiting for sign-in. Nothing was tested."); yield break; }
        }
        Check(cb.CloudSavesAvailable(), "signed in with a linked account");

        cb.ListCloudSaves();
        yield return Wait(30f);
        if (_event != "listed")
        {
            Say($"ListCloudSaves failed: {_reason}");
            Say("If that says \"not enabled\", this game doesn't have cloud saves yet. Nothing else was tested.");
            yield break;
        }
        var limits = cb.GetCloudLimits();
        Say($"limits: {CheddaBoards.SafeInt(limits["maxSlots"])} slots, {CheddaBoards.SafeInt(limits["maxBytes"])} bytes, {CheddaBoards.SafeInt(limits["minWriteGapSecs"])}s between writes; {_listed} slot(s) in use");
        Check(true, "ListCloudSaves");

        cb.DeleteCloudSave(slot);
        yield return Wait(30f);
        Check(_event == "deleted", $"start clean: slot {slot} deleted");

        string first = JsonUtility.ToJson(new SmokeSave { day = 1, name = "Ana María 日本語", items = new[] { "cheese", "grater" } });
        cb.SaveCloud(slot, first, "smoke: day 1");
        yield return Wait(60f);
        // Versions are opaque: one counter across every save, so never 1, 2, 3.
        int firstVersion = _event == "saved" ? CheddaBoards.SafeInt(_meta["version"]) : 0;
        Check(_event == "saved" && firstVersion > 0, "first save returns a version");
        Check(CheddaBoards.SafeInt(cb.GetCloudSaveMeta(slot)["version"]) == firstVersion, "the SDK remembers that version");

        cb.LoadCloud(slot);
        yield return Wait(30f);
        Check(_event == "loaded" && _data == first, "loads back exactly what was saved");
        if (_event == "loaded" && _data != null)
        {
            var back = JsonUtility.FromJson<SmokeSave>(_data);
            Check(back.day == 1 && back.name == "Ana María 日本語" && back.items.Length == 2, "JsonUtility reads it");
        }

        // Three saves in a row: the SDK sends the newest one, after the write gap.
        for (int day = 2; day <= 4; day++)
            cb.SaveCloud(slot, JsonUtility.ToJson(new SmokeSave { day = day, name = "burst", items = new string[0] }), "smoke: day " + day);
        yield return Wait(90f);
        Check(_event == "saved" && CheddaBoards.SafeInt(_meta["version"]) > firstVersion && (string)_meta["summary"] == "smoke: day 4",
              "three quick saves became one write of the newest data");

        cb.LoadCloud(slot);
        yield return Wait(30f);
        Check(_event == "loaded" && _data != null && JsonUtility.FromJson<SmokeSave>(_data).day == 4, "the cloud holds the newest of the three");

        cb.ListCloudSaves();
        yield return Wait(30f);
        Check(_event == "listed" && !cb.IsCloudNewer(slot), "IsCloudNewer is false for our own save");

        cb.DeleteCloudSave(slot);
        yield return Wait(30f);
        Check(_event == "deleted", "delete");

        cb.LoadCloud(slot);
        yield return Wait(30f);
        Check(_event == "loaded" && _data == null, "deleted slot loads as empty");

        Say($"DONE: {_pass} passed, {_fail} failed");
    }

    [System.Serializable]
    private class SmokeSave
    {
        public int day;
        public string name;
        public string[] items;
    }

    private IEnumerator Wait(float seconds)
    {
        _event = "";
        _reason = "";
        float until = Time.realtimeSinceStartup + seconds;
        while (_event == "" && Time.realtimeSinceStartup < until) yield return null;
        if (_event == "") { _event = "timeout"; _reason = "no answer"; }
    }

    private void Check(bool ok, string what)
    {
        if (ok) { _pass++; Debug.Log("[CloudSmoke] PASS  " + what); }
        else { _fail++; Debug.LogError($"[CloudSmoke] FAIL  {what} (last event: {_event} {_reason})"); }
    }

    private void Say(string message)
    {
        Debug.Log("[CloudSmoke] " + message);
    }
}
