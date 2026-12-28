using Unity.AI.Navigation;
using Unity.MLAgents.Actuators;
using Unity.MLAgents.Policies;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

// =====================================================================
// Tools > Relics > RL Boss
//   Set Up Boss In Open Scene  : gives the Lord Commander in the open scene
//                                the RL brain (agent + analyzer + settings)
//   Build Training Scene       : makes LordCommander_Training.unity with
//                                several arenas (boss + fake player + referee)
// =====================================================================

public static class LordCommanderRLSetup
{
    private const string Root = "Assets/AI enemy essentials/";
    // copy of the Level 1 boss (same attacks, phases, sword) - remake it from Level 1 if you change him there
    private const string BossPrefab = Root + "RL/Lord Commander RL.prefab";
    private const string RewardsPath = Root + "RL/BossRewardSettings_LordCommander.asset";
    private const string ScenePath = Root + "Training/Scenes/LordCommander_Training.unity";
    private const int ArenaCount = 16;
    private const float ArenaSpacing = 45f;
    private const float GroundSize = 30f;

    [MenuItem("Tools/Relics/RL Boss/Set Up Boss In Open Scene")]
    public static void SetUpOpenScene()
    {
        RLLordCommanderBoss[] bosses = Object.FindObjectsOfType<RLLordCommanderBoss>(true);
        if (bosses.Length == 0) { Debug.LogWarning("No Lord Commander in the open scene."); return; }
        foreach (RLLordCommanderBoss b in bosses) Configure(b.gameObject, false);
        EditorSceneManager.MarkSceneDirty(bosses[0].gameObject.scene);
        Debug.Log("RL brain added to " + bosses.Length + " Lord Commander(s). Save the scene.");
    }

    /// Adds / configures the analyzer, the agent and its Behavior Parameters.
    public static LordCommanderAgent Configure(GameObject boss, bool training)
    {
        PlayerCombatAnalyzer analyzer = boss.GetComponent<PlayerCombatAnalyzer>();
        if (analyzer == null) analyzer = Undo.AddComponent<PlayerCombatAnalyzer>(boss);
        SerializedObject sa = new SerializedObject(analyzer);
        SerializedProperty dbg = sa.FindProperty("showDebug");
        if (dbg != null) dbg.boolValue = false;
        sa.ApplyModifiedPropertiesWithoutUndo();

        LordCommanderAgent agent = boss.GetComponent<LordCommanderAgent>();
        if (agent == null) agent = Undo.AddComponent<LordCommanderAgent>(boss);
        agent.MaxStep = 0;
        agent.useBrain = true;

        BehaviorParameters bp = boss.GetComponent<BehaviorParameters>();
        bp.BehaviorName = LordCommanderAgent.BehaviorNameId;
        bp.BrainParameters.VectorObservationSize = LordCommanderAgent.ObservationCount;
        bp.BrainParameters.NumStackedVectorObservations = 1;
        bp.BrainParameters.ActionSpec = ActionSpec.MakeDiscrete(LordCommanderAgent.MoveChoices, LordCommanderAgent.CombatChoices);
        bp.BehaviorType = BehaviorType.Default;
        bp.UseChildSensors = false;

        EditorUtility.SetDirty(analyzer);
        EditorUtility.SetDirty(agent);
        EditorUtility.SetDirty(bp);
        return agent;
    }

    public static BossRewardSettings GetOrCreateRewards()
    {
        BossRewardSettings r = AssetDatabase.LoadAssetAtPath<BossRewardSettings>(RewardsPath);
        if (r != null) return r;
        r = ScriptableObject.CreateInstance<BossRewardSettings>();
        AssetDatabase.CreateAsset(r, RewardsPath);
        AssetDatabase.SaveAssets();
        return r;
    }

    [MenuItem("Tools/Relics/RL Boss/Build Training Scene")]
    public static void BuildTrainingScene()
    {
        if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;

        GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(BossPrefab);
        if (prefab == null) { Debug.LogError("Boss prefab not found: " + BossPrefab); return; }
        BossRewardSettings rewards = GetOrCreateRewards();

        if (!AssetDatabase.IsValidFolder(Root + "Training/Scenes")) AssetDatabase.CreateFolder(Root + "Training", "Scenes");
        var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

        // ---- grounds first, one NavMesh for all ----
        GameObject[] roots = new GameObject[ArenaCount];
        for (int i = 0; i < ArenaCount; i++)
        {
            GameObject root = new GameObject("Arena " + i);
            root.transform.position = new Vector3((i % 4) * ArenaSpacing, 0f, (i / 4) * ArenaSpacing);
            GameObject ground = GameObject.CreatePrimitive(PrimitiveType.Cube);
            ground.name = "Ground";
            ground.transform.SetParent(root.transform, false);
            ground.transform.localPosition = new Vector3(0f, -0.5f, 0f);
            ground.transform.localScale = new Vector3(GroundSize, 1f, GroundSize);
            // low walls so nobody walks off
            for (int w = 0; w < 4; w++)
            {
                GameObject wall = GameObject.CreatePrimitive(PrimitiveType.Cube);
                wall.name = "Wall";
                wall.transform.SetParent(root.transform, false);
                float h = GroundSize * 0.5f;
                wall.transform.localPosition = w < 2 ? new Vector3(w == 0 ? -h : h, 1f, 0f) : new Vector3(0f, 1f, w == 2 ? -h : h);
                wall.transform.localScale = w < 2 ? new Vector3(0.5f, 2f, GroundSize) : new Vector3(GroundSize, 2f, 0.5f);
            }
            roots[i] = root;
        }

        GameObject navObject = new GameObject("NavMesh Surface");
        NavMeshSurface surface = navObject.AddComponent<NavMeshSurface>();
        surface.BuildNavMesh();
        if (surface.navMeshData != null)
        {
            string navPath = ScenePath.Replace(".unity", "_NavMesh.asset");
            AssetDatabase.CreateAsset(surface.navMeshData, AssetDatabase.GenerateUniqueAssetPath(navPath));
        }

        // ---- fighters + referee ----
        for (int i = 0; i < ArenaCount; i++)
        {
            Transform root = roots[i].transform;

            Transform bossSpawn = new GameObject("Boss Spawn").transform;
            bossSpawn.SetParent(root, false);
            bossSpawn.localPosition = new Vector3(0f, 0f, 5f);
            Transform botSpawn = new GameObject("Bot Spawn").transform;
            botSpawn.SetParent(root, false);
            botSpawn.localPosition = new Vector3(0f, 0f, -5f);

            GameObject boss = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
            boss.name = "Lord Commander";
            boss.transform.SetParent(root, false);
            boss.transform.position = bossSpawn.position;
            // no loot, no HUD markers in training
            foreach (System.Type t in new[] { typeof(EnemyLoot), typeof(BossLockOnDot), typeof(EnemyDetectionIndicator), typeof(LockOnTarget) })
            {
                Component c = boss.GetComponent(t);
                if (c != null) Object.DestroyImmediate(c);
            }
            RLLordCommanderBoss lc = boss.GetComponent<RLLordCommanderBoss>();
            lc.trainingMode = true;
            LordCommanderAgent agent = Configure(boss, true);

            GameObject bot = GameObject.CreatePrimitive(PrimitiveType.Capsule);
            bot.name = "Fake Player";
            bot.transform.SetParent(root, false);
            bot.transform.position = botSpawn.position + Vector3.up;
            Rigidbody rb = bot.AddComponent<Rigidbody>();
            rb.constraints = RigidbodyConstraints.FreezeRotation;
            FakePlayerBot fb = bot.AddComponent<FakePlayerBot>();
            // tougher than the default bot so the boss can lose too (the real player heals, dodges, parries)
            SerializedObject so = new SerializedObject(fb);
            so.FindProperty("maxHealth").intValue = 380;
            so.FindProperty("swordDamage").intValue = 20;
            so.FindProperty("reactBonus").floatValue = 0.25f;
            so.ApplyModifiedPropertiesWithoutUndo();

            BossTrainingArena arena = root.gameObject.AddComponent<BossTrainingArena>();
            arena.agent = agent;
            arena.bot = fb;
            arena.rewards = rewards;
            arena.bossSpawn = bossSpawn;
            arena.botSpawn = botSpawn;
            arena.arenaRadius = GroundSize * 0.4f;
            arena.logEpisodes = i == 0;
        }

        // ---- light and camera ----
        GameObject lightObject = new GameObject("Directional Light");
        Light light = lightObject.AddComponent<Light>();
        light.type = LightType.Directional;
        lightObject.transform.rotation = Quaternion.Euler(50f, -30f, 0f);

        GameObject cam = new GameObject("Main Camera");
        cam.tag = "MainCamera";
        cam.AddComponent<Camera>();
        cam.transform.position = new Vector3(ArenaSpacing * 1.5f, 150f, ArenaSpacing * 1.5f - 90f);
        cam.transform.rotation = Quaternion.Euler(60f, 0f, 0f);

        EditorSceneManager.SaveScene(scene, ScenePath);
        Debug.Log("Training scene built: " + ScenePath + "  (" + ArenaCount + " arenas). Start training with:  mlagents-learn \"" +
                  Root + "Training/LordCommander.yaml\" --run-id=LordCommander_v1   then press Play.");
    }
}
