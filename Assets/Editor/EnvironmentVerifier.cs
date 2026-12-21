using System;
using System.IO;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Unity.MLAgents;
using Unity.MLAgents.Actuators;
using Unity.MLAgents.Demonstrations;
using Unity.MLAgents.Policies;

public static class EnvironmentVerifier
{
    public static void Verify()
    {
        var agentAssembly = typeof(Agent).Assembly;
        string assemblyName = agentAssembly.GetName().Name;

        Debug.Log(
            $"ML_AGENTS_VERIFY unity={Application.unityVersion} " +
            $"assembly={assemblyName} " +
            $"agentType={typeof(Agent).FullName}"
        );

        if (assemblyName != "Unity.ML-Agents")
        {
            throw new InvalidOperationException(
                $"Unexpected ML-Agents assembly: {assemblyName ?? "<missing>"}"
            );
        }
    }

    /// <summary>
    /// 阶段2无场景验证：在 Unity Editor 内实例化规则状态源，
    /// 用确定性牌序与教师策略完整跑完一局，防止无限循环。
    /// </summary>
    public static void VerifyCardBattleHeuristic()
    {
        var gameObject = new GameObject("CardBattleRuleVerifier");
        try
        {
            var game = gameObject.AddComponent<CardGameManager>();
            game.ResetBattle();

            string initialHand = string.Empty;
            for (int i = 0; i < game.HandCount; i++)
            {
                if (i > 0)
                {
                    initialHand += ",";
                }
                initialHand += game.Hand[i].Id;
            }

            if (initialHand != "2,5,6,0,3")
            {
                throw new InvalidOperationException(
                    $"Unexpected deterministic opening hand: {initialHand}"
                );
            }

            int decisions = 0;
            while (!game.IsBattleOver && decisions < 200)
            {
                decisions++;
                bool play = CardGameAgent.SelectHeuristicAction(
                    game, out int mode, out int slot
                ) && mode == CardGameAgent.ActionPlayCard;

                if (play)
                {
                    game.PlayCard(slot);
                }
                else
                {
                    game.EndPlayerTurn();
                }
            }

            Debug.Log(
                $"CARD_BATTLE_VERIFY opening={initialHand} " +
                $"won={game.PlayerWon} turn={game.TurnNumber} " +
                $"playerHp={game.PlayerHp} enemyHp={game.EnemyHp} " +
                $"decisions={decisions}"
            );

            if (!game.IsBattleOver || !game.PlayerWon)
            {
                throw new InvalidOperationException(
                    "Deterministic heuristic simulation did not finish with a win."
                );
            }
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(gameObject);
        }
    }

    /// <summary>
    /// 生成可直接运行的 CardBattle.unity：
    /// 挂好 Manager/Agent/UI/BehaviorParameters/DemonstrationRecorder，默认 HeuristicOnly。
    /// UI 占位布局由 CardGameUI 在可见 Play 模式自动构建。
    /// </summary>
    public static void BuildCardBattleScene()
    {
        const string scenePath = "Assets/Scenes/CardBattle.unity";
        ConfigureCardBattleSprites();

        if (!AssetDatabase.IsValidFolder("Assets/Scenes"))
        {
            AssetDatabase.CreateFolder("Assets", "Scenes");
        }
        if (!AssetDatabase.IsValidFolder("Assets/Demonstrations"))
        {
            AssetDatabase.CreateFolder("Assets", "Demonstrations");
        }

        Scene scene = EditorSceneManager.NewScene(
            NewSceneSetup.EmptyScene,
            NewSceneMode.Single
        );

        var cameraGo = new GameObject("Main Camera");
        cameraGo.tag = "MainCamera";
        var camera = cameraGo.AddComponent<Camera>();
        camera.clearFlags = CameraClearFlags.SolidColor;
        camera.backgroundColor = new Color(0.035f, 0.045f, 0.07f, 1f);
        camera.cullingMask = 0;
        camera.orthographic = true;
        cameraGo.transform.position = new Vector3(0f, 0f, -10f);

        var root = new GameObject("CardBattleRoot");
        var manager = root.AddComponent<CardGameManager>();
        var agent = root.AddComponent<CardGameAgent>();
        var gameUI = root.AddComponent<CardGameUI>();

        // Agent 带有 [RequireComponent(typeof(BehaviorParameters))]，这里必须复用自动添加的组件。
        var behaviorParameters = root.GetComponent<BehaviorParameters>();
        if (behaviorParameters == null)
        {
            behaviorParameters = root.AddComponent<BehaviorParameters>();
        }
        var serialized = new SerializedObject(behaviorParameters);
        serialized.FindProperty("m_BehaviorName").stringValue = "CardBattle";
        serialized.FindProperty("m_BehaviorType").enumValueIndex = (int)BehaviorType.HeuristicOnly;
        serialized.FindProperty("m_BrainParameters.VectorObservationSize").intValue =
            CardGameAgent.ObservationSize;
        serialized.FindProperty("m_BrainParameters.NumStackedVectorObservations").intValue = 1;

        SerializedProperty actionSpec =
            serialized.FindProperty("m_BrainParameters.m_ActionSpec");
        actionSpec.FindPropertyRelative("m_NumContinuousActions").intValue = 0;
        SerializedProperty branchSizes = actionSpec.FindPropertyRelative("BranchSizes");
        branchSizes.arraySize = 2;
        branchSizes.GetArrayElementAtIndex(0).intValue = 2;
        branchSizes.GetArrayElementAtIndex(1).intValue = 10;
        serialized.ApplyModifiedPropertiesWithoutUndo();

        var agentSerialized = new SerializedObject(agent);
        agentSerialized.FindProperty("manager").objectReferenceValue = manager;
        agentSerialized.FindProperty("decisionIntervalSeconds").floatValue = 0.85f;
        agentSerialized.FindProperty("resultDisplaySeconds").floatValue = 2.0f;
        agentSerialized.ApplyModifiedPropertiesWithoutUndo();

        var uiSerialized = new SerializedObject(gameUI);
        uiSerialized.FindProperty("manager").objectReferenceValue = manager;
        uiSerialized.FindProperty("backgroundSwapSeconds").floatValue = 0.5f;
        uiSerialized.FindProperty("cardPlayAnimationSeconds").floatValue = 0.65f;
        uiSerialized.FindProperty("backgroundSpriteA").objectReferenceValue =
            LoadSprite("bg_1.jpg");
        uiSerialized.FindProperty("backgroundSpriteB").objectReferenceValue =
            LoadSprite("bg_2.jpg");
        uiSerialized.FindProperty("enemySprite").objectReferenceValue =
            LoadSprite("enemy.png");
        uiSerialized.FindProperty("playerSprite").objectReferenceValue =
            LoadSprite("player.png");
        uiSerialized.FindProperty("enemyIntentSprite").objectReferenceValue =
            LoadSprite("intent_attack.png");
        uiSerialized.FindProperty("enemyDefendIntentSprite").objectReferenceValue =
            LoadSprite("intent_defend.png");
        uiSerialized.FindProperty("blockIconSprite").objectReferenceValue =
            LoadSprite("block_shield.png");
        uiSerialized.FindProperty("vulnerableIconSprite").objectReferenceValue =
            LoadSprite("vulnerable.png");
        uiSerialized.FindProperty("hpBarBackgroundSprite").objectReferenceValue =
            LoadSprite("hp_bar_empty.png");
        uiSerialized.FindProperty("hpBarFillSprite").objectReferenceValue =
            LoadSprite("hp_bar_full.png");
        uiSerialized.FindProperty("victorySprite").objectReferenceValue =
            LoadSprite("victory.png");
        uiSerialized.FindProperty("defeatSprite").objectReferenceValue =
            LoadSprite("defeat.png");

        SerializedProperty cardSprites = uiSerialized.FindProperty("cardSprites");
        string[] cardSpriteFiles =
        {
            "card_0_strike.jpg",
            "card_1_defend.jpg",
            "card_2_bash.jpg",
            "card_3_heavy.jpg",
            "card_4_double.jpg",
            "card_5_shrug.jpg",
            "card_6_ironwave.jpg"
        };
        cardSprites.arraySize = cardSpriteFiles.Length;
        for (int i = 0; i < cardSpriteFiles.Length; i++)
        {
            cardSprites.GetArrayElementAtIndex(i).objectReferenceValue =
                LoadSprite(cardSpriteFiles[i]);
        }
        uiSerialized.ApplyModifiedPropertiesWithoutUndo();

        var recorder = root.AddComponent<DemonstrationRecorder>();
        recorder.Record = false;
        recorder.NumStepsToRecord = 0;
        recorder.DemonstrationName = "CardBattle";
        recorder.DemonstrationDirectory = "Assets/Demonstrations";

        EditorSceneManager.SaveScene(scene, scenePath);
        EditorBuildSettings.scenes = new[]
        {
            new EditorBuildSettingsScene(scenePath, true)
        };
        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();

        Debug.Log(
            $"CARD_BATTLE_SCENE_BUILT path={scenePath} " +
            $"observation={CardGameAgent.ObservationSize} action=[2,10]"
        );
    }

    /// <summary>把 Assets/UI/Sprites 下的 jpg/png 全部配置为 uGUI Sprite。</summary>
    public static void ConfigureCardBattleSprites()
    {
        const string assetFolder = "Assets/UI/Sprites";
        string absoluteFolder = Path.Combine(Directory.GetCurrentDirectory(), assetFolder);
        if (!Directory.Exists(absoluteFolder))
        {
            Debug.LogWarning($"CARD_BATTLE_SPRITES missing folder: {absoluteFolder}");
            return;
        }

        foreach (string file in Directory.GetFiles(absoluteFolder))
        {
            string extension = Path.GetExtension(file).ToLowerInvariant();
            if (extension != ".png" && extension != ".jpg" && extension != ".jpeg")
            {
                continue;
            }

            string assetPath = $"{assetFolder}/{Path.GetFileName(file)}";
            AssetDatabase.ImportAsset(assetPath, ImportAssetOptions.ForceUpdate);
            var importer = AssetImporter.GetAtPath(assetPath) as TextureImporter;
            if (importer == null)
            {
                continue;
            }

            importer.textureType = TextureImporterType.Sprite;
            importer.spriteImportMode = SpriteImportMode.Single;
            importer.spritePixelsPerUnit = 100f;
            importer.alphaIsTransparency = extension == ".png";
            // 卡牌在大纹理缩小显示时使用 mipmap + 三线性采样，避免发糊与闪烁。
            importer.mipmapEnabled = true;
            importer.maxTextureSize = 4096;
            importer.filterMode = FilterMode.Trilinear;
            importer.npotScale = TextureImporterNPOTScale.None;
            importer.wrapMode = TextureWrapMode.Clamp;
            importer.textureCompression = TextureImporterCompression.Uncompressed;
            importer.SaveAndReimport();
        }

        AssetDatabase.Refresh();
    }

    private static Sprite LoadSprite(string fileName)
    {
        Sprite sprite = AssetDatabase.LoadAssetAtPath<Sprite>(
            $"Assets/UI/Sprites/{fileName}"
        );
        if (sprite == null)
        {
            Debug.LogWarning($"CARD_BATTLE_SPRITE_MISSING {fileName}");
        }
        return sprite;
    }

    /// <summary>构建 Windows 训练/录制播放器：Build/CardBattle/CardBattle.exe。</summary>
    public static void BuildCardBattlePlayer()
    {
        const string buildDirectory = "Build/CardBattle";
        const string executablePath = buildDirectory + "/CardBattle.exe";
        Directory.CreateDirectory(
            Path.Combine(Directory.GetCurrentDirectory(), buildDirectory)
        );

        var buildOptions = new BuildPlayerOptions
        {
            scenes = new[] { "Assets/Scenes/CardBattle.unity" },
            locationPathName = executablePath,
            target = BuildTarget.StandaloneWindows64,
            options = BuildOptions.None
        };

        BuildReport report = BuildPipeline.BuildPlayer(buildOptions);
        if (report.summary.result != BuildResult.Succeeded)
        {
            throw new InvalidOperationException(
                $"CardBattle player build failed: {report.summary.result}"
            );
        }

        Debug.Log(
            $"CARD_BATTLE_PLAYER_BUILT path={executablePath} " +
            $"size={report.summary.totalSize}"
        );
    }

}
