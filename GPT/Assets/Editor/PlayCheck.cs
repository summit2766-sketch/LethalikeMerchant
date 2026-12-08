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
        if (error == null) Debug.Log("[PlayCheck] PASS · shelter / equipment / hit feedback / physical cargo / sale / rehire / wipe / third settlement");
        else Debug.LogError("[PlayCheck] " + error);
        if (EditorApplication.isPlayingOrWillChangePlaymode) EditorApplication.ExitPlaymode();
    }

    static void Require(bool ok, string reason)
    {
        if (!ok) throw new InvalidOperationException(reason);
    }

    static IEnumerator CheckAmbush(World world, Party party)
    {
        step="checking the watchman's warning and emergence";
        Require(world.Guards.Length==5 && !world.Guards[3].gameObject.activeSelf &&
            !world.Guards[4].gameObject.activeSelf && world.AmbushState==0,"Sentries should begin behind shut doors.");
        var sentry=world.Guards[3];
        Vector3 inside=sentry.position+Vector3.up*1.35f, outside=inside+sentry.forward*2.62f;
        bool DoorBlocks() => Physics.Linecast(outside,inside,1<<27,QueryTriggerInteraction.Ignore);
        Require(DoorBlocks(),"Closed side door has no physical barrier.");
        string sound="";
        void Listen(Vector3 spot,string kind) { sound=kind; }
        world.OnSound+=Listen;
        try
        {
            world.MakeNoise(world.CartOrigin,200);
            Require(world.AmbushState==0,"Noise at the wagon woke a sentry.");
            world.MakeNoise(outside,1.5f);
            float warning=Time.time;
            Require(world.AmbushState==1 && sound=="rattle" && !sentry.gameObject.activeSelf && DoorBlocks(),
                "The guard emerged without a closed-door warning.");
            while(!sentry.gameObject.activeSelf) yield return null;
            Physics.SyncTransforms();
            Require(Time.time-warning>=1.5f && world.AmbushState==2 && sound=="alarm" && !DoorBlocks() &&
                (sentry.position+Vector3.up*1.35f-inside).sqrMagnitude<.36f &&
                !world.Guards[4].gameObject.activeSelf,"Warning, guardroom position or opened gate is incorrect.");

            step="acquiring a pursuit and reaching safe ground";
            party.Place(0,new Vector3(-5,.06f,4.25f));
            var patroller=world.Guards[1];
            Vector3 oldPosition=patroller.position;
            Quaternion oldRotation=patroller.rotation;
            patroller.SetPositionAndRotation(party.Positions[0]+Vector3.forward*2.5f,Quaternion.LookRotation(Vector3.back));
            world.TickGuards(party.Positions,party.Alive,(id,at)=>{throw new InvalidOperationException("Out-of-range guard dealt damage.");},party.EyeHeights);
            Require(world.IsPursued(0),"Visible player was not pursued.");
            patroller.SetPositionAndRotation(oldPosition,oldRotation);
            party.Place(0,world.Spawn(0));
            world.TickGuards(party.Positions,party.Alive,(id,at)=>{throw new InvalidOperationException("Safe wagon was attacked.");},party.EyeHeights);
            Require(!world.IsPursued(0),"Pursuit survived gathering at the wagon.");
        }
        finally { world.OnSound-=Listen; }
    }

    static IEnumerator CheckLoadout(MerchantGame game, Party party, World world, Cart cart, Action<string,int> send)
    {
        step = "checking a crouch-only shelter";
        var back = Array.Find(world.GetComponentsInChildren<Transform>(), t => t.name == "은신처 등판");
        Require(back != null, "No shelter in the dungeon.");
        Vector3 pocket = back.position - Vector3.forward * 1.15f;
        pocket.y = .06f;
        bool Fits(float height) => !Physics.CheckCapsule(pocket+Vector3.up*.29f,
            pocket+Vector3.up*(height-.29f), .29f, 1<<27, QueryTriggerInteraction.Ignore);
        Require(Fits(1.12f) && !Fits(1.78f), "Shelter clearance must admit only a crouched human.");
        Require(world.Hidden(pocket,.91f) && !world.Hidden(pocket,1.57f) &&
            !world.Hidden(pocket + Vector3.back*2,.91f), "Shelter grants concealment outside its crouch pocket.");

        step = "packing and equipping three distinct items";
        // A clear patch of ground just inside the mine, away from the cart and patrol routes.
        party.Place(0,new Vector3(-5,.06f,4.25f));
        int Pack(string name, int slot)
        {
            int id = Array.FindIndex(cart.Items,t => t.name == name);
            Require(id >= 0, "Missing equipment: "+name);
            cart.OpenCache(id);
            var body = cart.Items[id].GetComponent<Rigidbody>();
            body.position = party.Eye(0)+Vector3.forward*1.55f;
            body.rotation = Quaternion.identity;
            Physics.SyncTransforms();
            send("grab",0);
            Require(cart.HeldItem(0)==id,"Could not pick up "+name);
            send("stow",0);
            Require(cart.HeldItem(0)<0 && cart.SlotItem(0,slot)==id && !body.gameObject.activeSelf,
                "Stowing failed for "+name);
            return id;
        }
        int medicine=Pack("치유 약병",1), shield=Pack("문장 방패",2), sword=Pack("부장용 장검",3);
        string cue=null;
        int hp=0;
        void Observe(string kind,int remaining) { cue=kind; hp=remaining; }
        party.OnFeedback+=Observe;
        try
        {
            send("slot",1);
            Require(cart.HeldItem(0)==medicine && cart.ActiveSlot(0)==1,"Potion did not equip.");
            send("use",0);
            Require(cue=="healthy" && hp==3 && !cart.Consumed(medicine),"Full health wasted the potion.");
            var guard=world.Guards[0];
            Vector3 patrolPoint=guard.position;
            var hit=(Action<int,Vector3>)Delegate.CreateDelegate(typeof(Action<int,Vector3>), game,
                typeof(MerchantGame).GetMethod("Hit",BindingFlags.NonPublic|BindingFlags.Instance));
            void GuardContact()
            {
                guard.SetPositionAndRotation(party.Positions[0]+Vector3.forward,Quaternion.LookRotation(Vector3.back));
                world.TickGuards(party.Positions,party.Alive,hit,party.EyeHeights);
                guard.position=patrolPoint;
            }
            step = "receiving a guard hit and drinking a potion";
            GuardContact();
            Require(cue=="hit" && hp==2, "Unblocked contact did not deal damage and send a hit cue.");
            float flash=(float)typeof(MerchantGame).GetField("flashUntil",BindingFlags.NonPublic|BindingFlags.Instance).GetValue(game);
            Require(flash>Time.unscaledTime && game.GetComponent<AudioSource>()!=null,
                "Hit cue did not start the local flash and sound source.");
            float recoverAt=Time.time+.28f;
            while(Time.time<recoverAt) yield return null;
            send("use",0);
            Require(cue=="heal" && hp==3 && cart.Consumed(medicine) && cart.SlotItem(0,1)<0 &&
                cart.HeldItem(0)<0 && !cart.Items[medicine].gameObject.activeSelf,"Potion did not restore one HP and leave the belt.");

            step = "blocking a frontal guard strike";
            send("slot",2);
            Require(cart.HeldItem(0)==shield, "Shield did not equip.");
            float nextAttack=Time.time+1.40f;
            while(Time.time<nextAttack) yield return null;
            send("use",0);
            Require(cue=="guard","Shield did not raise.");
            GuardContact();
            Require(cue=="block" && hp==3,"Facing the attacker did not block damage.");

            step = "staggering and defeating a guard with the equipped sword";
            send("slot",3);
            Require(cart.HeldItem(0)==sword && cart.SlotItem(0,2)==shield && !cart.Items[shield].gameObject.activeSelf,
                "Switching equipment lost the shield.");
            for(int strike=0;strike<3;strike++)
            {
                float canSwing=Time.time+(strike==0?1.25f:.85f);
                while(Time.time<canSwing) yield return null;
                guard.SetPositionAndRotation(party.Positions[0]+Vector3.forward*2.15f,Quaternion.LookRotation(Vector3.back));
                send("use",0);
                bool standing=guard.gameObject.activeSelf;
                Require(strike<2 ? standing && cue=="strike" && Mathf.Abs(guard.forward.y)>.12f : !standing && cue=="down",
                    "Sword strike did not produce the expected guard reaction.");
                guard.position=patrolPoint;
            }
            send("slot",0);
            Require(!cart.IsHolding(0) && cart.SlotItem(0,3)==sword,"Could not put away the sword.");
            send("slot",3); send("drop",0);
            party.Place(0,new Vector3(-2,.06f,4.25f));
            send("slot",2); send("drop",0);
            Require(!cart.IsHolding(0) && cart.SlotItem(0,2)<0 && cart.SlotItem(0,3)<0,
                "Dropping equipment should free its reserved belt slots for the bulky chest.");
        }
        finally { party.OnFeedback-=Observe; }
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
        var panel = typeof(MerchantGame).GetField("panel", BindingFlags.Instance | BindingFlags.NonPublic);
        void Send(string command, int value = 0) => party.SendAction(run.epoch + "/" + command, value);
        void StandAt(Vector3 p) => party.Place(0, new Vector3(p.x, .08f, p.z - 1.75f));
        void Depart(int destination)
        {
            StandAt(world.Board);
            Send("depart", destination);
            Require(run.stage == Stage.Expedition && run.destination == destination, "Board did not dispatch the party.");
            var dressing = world.GetComponentInChildren<DungeonAtmosphere>();
            var surface = Resources.Load<Material>("DungeonAtlas");
            Require(surface && surface.mainTexture && surface.GetTexture("_BumpMap") && Resources.Load<Material>("DungeonEmbers"),
                "Dungeon materials or their imported textures are missing.");
            Require(dressing && Array.Exists(dressing.GetComponentsInChildren<MeshRenderer>(),
                renderer => renderer.sharedMaterial == surface && renderer.GetComponent<MeshFilter>().sharedMesh.vertexCount > 0),
                "Dungeon has no textured environment geometry.");
            // The pause panel releases the cursor and suppresses hardware movement. The host still simulates the world.
            panel.SetValue(game,"pause");
        }
        Rigidbody Item(string name)
        {
            var t = Array.Find(cart.Items, item => item.name == name);
            Require(t != null, "Expected recovery item missing: " + name);
            return t.GetComponent<Rigidbody>();
        }
        void MoveBody(Rigidbody b, Vector3 target)
        {
            cart.OpenCache(Array.IndexOf(cart.Items,b.transform));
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
        var ambush=CheckAmbush(world,party);
        while(ambush.MoveNext()) yield return null;
        var loadout=CheckLoadout(game,party,world,cart,Send);
        while(loadout.MoveNext()) yield return null;
        step = "grabbing and physically dropping the chest";
        var chest = Item("봉인된 공물궤");
        party.Place(0, world.CartOrigin + new Vector3(0, .72f, -1.22f));
        Vector3 start = party.Eye(0) + Vector3.forward * 1.05f;
        MoveBody(chest, start);
        Send("grab");
        Require(cart.IsHolding(0) && !chest.useGravity && cart.Cargo().Length == 0, "Could not grab the staged chest.");
        Send("stow");
        Require(cart.IsHolding(0) && chest.gameObject.activeSelf,"Bulky cargo should stay in the hands.");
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
