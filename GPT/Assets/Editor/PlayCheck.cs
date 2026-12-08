using System;
using System.Collections;
using System.Reflection;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

// Runs through the same solo commands as the UI. Positions are staged so nobody needs to pilot the test.
[InitializeOnLoad]
public static class PlayCheck
{
    const string Menu = "Dungeon Merchant/Check playable loop";
    const string Key = "DungeonMerchant.PlayCheck.";
    static IEnumerator steps;
    static string step = "entering the Guild scene";

    static PlayCheck()
    {
        EditorApplication.playModeStateChanged += OnPlayMode;
        if (SessionState.GetBool(Key + "active", false)) EditorApplication.update += Tick;
    }

    [MenuItem(Menu, true)]
    static bool Available() => !EditorApplication.isPlayingOrWillChangePlaymode && !EditorApplication.isCompiling;

    [MenuItem(Menu)]
    public static void Start()
    {
        if (!Available()) return;
        var guild = AssetDatabase.LoadAssetAtPath<SceneAsset>("Assets/Scenes/Guild.unity");
        if (!guild) throw new InvalidOperationException("Guild.unity is missing.");
        var previous = EditorSceneManager.playModeStartScene;
        SessionState.SetString(Key + "scene", previous ? AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(previous)) : "");
        SessionState.SetBool(Key + "active", true);
        SessionState.SetFloat(Key + "deadline", (float)EditorApplication.timeSinceStartup + 180f);
        EditorSceneManager.playModeStartScene = guild;
        steps = null;
        step = "entering the Guild scene";
        EditorApplication.update -= Tick;
        EditorApplication.update += Tick;
        EditorApplication.EnterPlaymode();
    }

    static void OnPlayMode(PlayModeStateChange change)
    {
        if (change == PlayModeStateChange.EnteredEditMode && SessionState.GetBool(Key + "active", false))
            Finish("Stopped before completing " + step);
    }

    static void Tick()
    {
        try
        {
            if (EditorApplication.timeSinceStartup > SessionState.GetFloat(Key + "deadline", 0))
                throw new TimeoutException("Timed out while " + step);
            if (!EditorApplication.isPlaying || !Application.isPlaying || EditorApplication.isCompiling) return;
            if (steps == null) steps = Scenario();
            if (!steps.MoveNext()) Finish(null);
        }
        catch (Exception e) { Finish(step + " — " + e.Message); }
    }

    static void Finish(string error)
    {
        SessionState.EraseBool(Key + "active");
        EditorApplication.update -= Tick;
        steps = null;
        string previous = AssetDatabase.GUIDToAssetPath(SessionState.GetString(Key + "scene", ""));
        EditorSceneManager.playModeStartScene = string.IsNullOrEmpty(previous) ? null : AssetDatabase.LoadAssetAtPath<SceneAsset>(previous);
        SessionState.EraseString(Key + "scene");
        SessionState.EraseFloat(Key + "deadline");
        if (error == null) Debug.Log("[PlayCheck] PASS · solo departure / physical cargo / sale / rehire / wipe / third settlement");
        else Debug.LogError("[PlayCheck] " + error);
        if (EditorApplication.isPlayingOrWillChangePlaymode) EditorApplication.ExitPlaymode();
    }

    static void Require(bool ok, string reason)
    {
        if (!ok) throw new InvalidOperationException(reason);
    }

    static IEnumerator Scenario()
    {
        MerchantGame game = null;
        while (!game || !game.GetComponent<Party>())
        {
            game = UnityEngine.Object.FindFirstObjectByType<MerchantGame>();
            yield return null;
        }
        game.SendMessage("StartSession", 0, SendMessageOptions.RequireReceiver);
        var party = game.GetComponent<Party>();
        var world = game.GetComponent<World>();
        var cart = game.GetComponent<Cart>();
        // Read the live ledger to observe outcomes. All changes go through actual player commands.
        var run = (RunState)typeof(MerchantGame).GetField("run", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(game);
        void Send(string command, int value = 0) => party.SendAction(run.epoch + "/" + command, value);
        void StandAt(Vector3 p) => party.Place(0, new Vector3(p.x, .08f, p.z - 1.75f));
        void Depart(int destination)
        {
            StandAt(world.Board);
            Send("depart", destination);
            Require(run.stage == Stage.Expedition && run.destination == destination, "Board did not dispatch the party.");
        }
        Rigidbody Item(string name)
        {
            var t = Array.Find(cart.Items, item => item.name == name);
            Require(t != null, "Expected recovery item missing: " + name);
            return t.GetComponent<Rigidbody>();
        }
        void MoveBody(Rigidbody b, Vector3 target)
        {
            b.position = target;
            b.rotation = Quaternion.identity;
            b.linearVelocity = b.angularVelocity = Vector3.zero;
            b.WakeUp();
            Physics.SyncTransforms();
        }
        void Sell(int id)
        {
            StandAt(world.Appraisal);
            Send("appraise", id);
            Require(run.lots[id].status == LotStatus.Appraised && run.lots[id].price > 0, "Appraisal failed.");
            StandAt(world.Stall);
            Send("list", id);
            Require(run.lots[id].status == LotStatus.Listed, "Stall did not list the lot.");
        }
        void Rehire()
        {
            int expected = run.purse - run.HireCost;
            StandAt(world.Recruit);
            Send("hire");
            Require(run.hired && run.purse == expected, "Rehire did not settle against the purse.");
        }

        step = "dispatching the first expedition";
        Require(party.Connected && party.Authority && run.stage == Stage.Village, "Solo village never started.");
        Depart(0);
        Require(run.outings == 1, "First expedition was not counted.");
        step = "grabbing and physically dropping the chest";
        var chest = Item("봉인된 공물궤");
        party.Place(0, world.CartOrigin + new Vector3(0, .72f, -1.22f));
        Vector3 start = party.Eye(0) + Vector3.forward * 1.05f;
        MoveBody(chest, start);
        Send("grab");
        Require(cart.IsHolding(0) && !chest.useGravity && cart.Cargo().Length == 0, "Could not grab the staged chest.");
        while (Vector3.Distance(chest.position, start) < .25f) yield return null;
        Send("turn", 15);
        float turnDeadline = Time.time + .4f;
        while (Time.time < turnDeadline) yield return null;
        Require(Quaternion.Angle(chest.rotation, Quaternion.identity) > 2, "Held cargo did not rotate.");
        float dropHeight = chest.position.y;
        Send("drop");
        Require(!cart.IsHolding(0) && chest.useGravity, "Chest was not released back to physics.");
        StandAt(world.CartOrigin + Vector3.back * 1.65f);
        while (chest.position.y > dropHeight - .35f || chest.linearVelocity.sqrMagnitude > .05f) yield return null;
        Require(cart.Cargo().Length == 1, "Resting chest did not land on the bed.");

        step = "closing the ramp and returning";
        float open = cart.RampAngle;
        Send("return");
        Require(cart.Closing, "Team at the cart could not initiate the return.");
        bool gateMoved = false;
        while (run.stage == Stage.Expedition)
        {
            gateMoved |= cart.RampAngle > open + 1;
            yield return null;
        }
        Require(gateMoved && run.stage == Stage.Village && run.lots.Count == 1 && run.lots[0].name == "봉인된 공물궤"
            && run.lots[0].status == LotStatus.Unappraised && run.lots[0].price == 0, "Return cargo or ramp motion was incorrect.");
        step = "appraising, selling, and rehiring";
        Sell(0);
        while (run.lots[0].status != LotStatus.Sold) yield return null;
        Require(run.purse == run.lots[0].price, "Sale settlement was incorrect.");
        Rehire();
        Depart(1);

        step = "losing the second expedition to a guard";
        MoveBody(cart.Items[0].GetComponent<Rigidbody>(), world.CartOrigin + Vector3.up * 1.4f);
        Require(cart.Cargo().Length == 1 && run.outings == 2, "Could not stage cargo for the wipe.");
        int purseBeforeWipe = run.purse;
        while (run.stage == Stage.Expedition)
        {
            var guard = world.Guards[0];
            party.Place(0, guard.position + guard.forward * .65f + Vector3.up * .06f);
            yield return null;
        }
        Require(run.stage == Stage.Village && run.lots.Count == 1 && run.purse == purseBeforeWipe,
            "Wipe did not return to village with the previous purse and no new cargo.");
        Rehire();
        Depart(0);
        step = "selling the final cargo and reaching the third-expedition ending";
        var book = Item("가죽 장정 성서");
        MoveBody(book, world.CartOrigin + Vector3.up * 1.1f);
        StandAt(world.CartOrigin + Vector3.back * 1.65f);
        Send("return");
        while (run.stage == Stage.Expedition) yield return null;
        Require(run.outings == 3 && run.stage == Stage.Village && run.lots.Count == 2 && run.lots[1].name == "가죽 장정 성서",
            "Third return did not allow final settlement.");
        Sell(1);
        while (run.lots[1].status != LotStatus.Sold) yield return null;
        Require(run.stage == Stage.Bankrupt && run.purse < RunState.Quota, "Under-quota third settlement did not end the campaign.");
    }
}
