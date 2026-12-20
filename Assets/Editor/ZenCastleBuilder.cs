using System.Collections.Generic;
using Unity.AI.Navigation;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.Rendering;
using UnityEngine.UI;

/// <summary>
/// Builds the Zen Castle stealth level in the open scene.
/// Menu: Tools > Zen Castle > Build Level. Safe to run again (it rebuilds its own objects).
/// Map legend: # wall, . floor, S Rex start, E exit. Row 0 is the north edge.
/// </summary>
public static class ZenCastleBuilder
{
    const float Cell = 4f;
    const float WallH = 2.8f;
    const float ModelScale = 0.15f;

    static readonly string[] Map =
    {
        "#####################",
        "#.......#.....#....E#",
        "#.#####.#.###.#.###.#",
        "#.#...#...#.#...#...#",
        "#.#.#.#####.#####.###",
        "#...#.....#.......#.#",
        "#.#####.###.#####.#.#",
        "#.....#...#.....#...#",
        "#####.#.#.#.###.###.#",
        "#.....#.#...#...#...#",
        "#.#####.#.###.#.#.###",
        "#.#.....#...#.#.#...#",
        "#.#.#####.###.#.###.#",
        "#S..#.....#.....#...#",
        "#####################"
    };

    static int W => Map[0].Length;
    static int H => Map.Length;
    static Vector3 CellPos(int x, int y) => new Vector3(x * Cell, 0f, (H - 1 - y) * Cell);
    static bool IsWall(int x, int y) => x < 0 || y < 0 || x >= W || y >= H || Map[y][x] == '#';

    // materials
    static Material matPlaster, matWood, matTatamiA, matTatamiB, matLantern, matVermilion, matGold, matLog, matCone, matPoof, matPost;
    static int wallLayer;

    struct GuardDef
    {
        public string name;
        public PatrolMode mode;
        public Vector2Int cell;
        public float yaw;
        public Vector2Int[] waypoints;
        public float speed;
        public float wait;
        public float scan;
        public float view;
    }

    [MenuItem("Tools/Zen Castle/Build Level")]
    public static void Build()
    {
        wallLayer = EnsureLayer("Wall");
        EnsureFolder("Assets/Materials");
        EnsureFolder("Assets/Scenes/NavMeshData");
        MakeMaterials();

        // --- clean up anything from a previous build --------------------------------
        foreach (var n in new[] { "ZenCastle", "Guards", "Waypoints", "Checkpoints", "ExitGate", "StartPoint", "GameManager", "HUD", "Lanterns" })
            DestroyByName(n);

        // The template's giant ground cube would show up around the castle: hide it (not deleted).
        var oldGround = GameObject.Find("Ground");
        if (oldGround != null) oldGround.SetActive(false);

        // --- level ------------------------------------------------------------------
        var castle = new GameObject("ZenCastle");
        BuildFloor(castle.transform);
        BuildWalls(castle.transform);

        var surface = castle.AddComponent<NavMeshSurface>();
        surface.collectObjects = CollectObjects.Children;
        surface.useGeometry = NavMeshCollectGeometry.PhysicsColliders;
        surface.layerMask = ~0;
        surface.BuildNavMesh();
        string navPath = "Assets/Scenes/NavMeshData/ZenCastleNavMesh.asset";
        AssetDatabase.DeleteAsset(navPath);
        AssetDatabase.CreateAsset(surface.navMeshData, navPath);
        EditorUtility.SetDirty(surface);

        // --- start / exit / checkpoints ---------------------------------------------
        Vector2Int startCell = Find('S'), exitCell = Find('E');
        var start = new GameObject("StartPoint");
        start.transform.SetPositionAndRotation(CellPos(startCell.x, startCell.y), Quaternion.Euler(0f, 90f, 0f));

        BuildExit(exitCell);

        var cpRoot = new GameObject("Checkpoints");
        BuildCheckpoint(cpRoot.transform, 1, new Vector2Int(7, 9), new Vector2Int(7, 9), 0f);
        BuildCheckpoint(cpRoot.transform, 2, new Vector2Int(11, 5), new Vector2Int(11, 4), 180f);
        BuildCheckpoint(cpRoot.transform, 3, new Vector2Int(17, 4), new Vector2Int(17, 3), 90f);

        BuildLanterns(startCell, exitCell);

        // --- Rex --------------------------------------------------------------------
        Transform rexRoot = BuildRex(start.transform);

        // --- guards -----------------------------------------------------------------
        var guardsRoot = new GameObject("Guards");
        var wpRoot = new GameObject("Waypoints");
        var guards = new[]
        {
            new GuardDef { name = "Guard_Patrol_1", mode = PatrolMode.Patrol, cell = new Vector2Int(4, 11), yaw = 90f,
                waypoints = new[] { new Vector2Int(4, 11), new Vector2Int(7, 11) }, speed = 1.9f, wait = 1.5f, view = 8f },
            new GuardDef { name = "Guard_Patrol_2", mode = PatrolMode.Patrol, cell = new Vector2Int(11, 8), yaw = 0f,
                waypoints = new[] { new Vector2Int(11, 8), new Vector2Int(11, 6) }, speed = 1.7f, wait = 1.8f, view = 8f },
            new GuardDef { name = "Guard_Patrol_3", mode = PatrolMode.Patrol, cell = new Vector2Int(14, 5), yaw = 90f,
                waypoints = new[] { new Vector2Int(14, 5), new Vector2Int(16, 5) }, speed = 2.0f, wait = 1.2f, view = 8f },
            new GuardDef { name = "Guard_Stationary_1", mode = PatrolMode.Stationary, cell = new Vector2Int(9, 11), yaw = 0f,
                scan = 20f, view = 9f },
            new GuardDef { name = "Guard_Stationary_2", mode = PatrolMode.Stationary, cell = new Vector2Int(17, 1), yaw = 90f,
                scan = 30f, view = 9f },
        };
        foreach (var g in guards) BuildGuard(guardsRoot.transform, wpRoot.transform, g);

        // --- camera, lighting, HUD, manager -----------------------------------------
        var cam = SetupCameraAndLighting(rexRoot, start.transform);
        var msgText = BuildHud();

        var gmGo = new GameObject("GameManager");
        var gm = gmGo.AddComponent<GameManager>();
        gm.rex = rexRoot.GetComponent<RexController>();
        gm.cameraFollow = cam.GetComponent<CameraFollow>();
        gm.startPoint = start.transform;
        gm.messageText = msgText;
        gm.logMaterial = matLog;
        gm.poofMaterial = matPoof;

        RexAnimationBuilder.BakeAndAssign();

        EditorSceneManager.MarkSceneDirty(EditorSceneManager.GetActiveScene());
        EditorSceneManager.SaveScene(EditorSceneManager.GetActiveScene());
        AssetDatabase.SaveAssets();
        Debug.Log("Zen Castle built: " + guards.Length + " guards, 3 checkpoints. Press Play!");
    }

    // ============================== level geometry ===================================

    static void BuildFloor(Transform parent)
    {
        var floors = new GameObject("Floor");
        floors.transform.SetParent(parent, false);

        var baseGo = GameObject.CreatePrimitive(PrimitiveType.Cube);
        baseGo.name = "FloorBase";
        baseGo.transform.SetParent(floors.transform, false);
        baseGo.transform.position = new Vector3((W - 1) * 0.5f * Cell, -0.25f, (H - 1) * 0.5f * Cell);
        baseGo.transform.localScale = new Vector3(W * Cell, 0.5f, H * Cell);
        baseGo.GetComponent<Renderer>().sharedMaterial = matWood;

        for (int y = 0; y < H; y++)
        {
            for (int x = 0; x < W; x++)
            {
                if (IsWall(x, y)) continue;
                var tile = GameObject.CreatePrimitive(PrimitiveType.Cube);
                tile.name = "Tatami_" + x + "_" + y;
                Object.DestroyImmediate(tile.GetComponent<Collider>());
                tile.transform.SetParent(floors.transform, false);
                tile.transform.position = CellPos(x, y) + Vector3.up * 0.02f;
                tile.transform.localScale = new Vector3(Cell - 0.14f, 0.04f, Cell - 0.14f);
                tile.GetComponent<Renderer>().sharedMaterial = ((x + y) % 2 == 0) ? matTatamiA : matTatamiB;
            }
        }
    }

    static void BuildWalls(Transform parent)
    {
        var walls = new GameObject("Walls");
        walls.transform.SetParent(parent, false);

        for (int y = 0; y < H; y++)
        {
            int x = 0;
            while (x < W)
            {
                if (!IsWall(x, y)) { x++; continue; }
                int x0 = x;
                while (x < W && IsWall(x, y)) x++;
                int x1 = x - 1;

                float len = (x1 - x0 + 1) * Cell;
                float cx = (x0 + x1) * 0.5f * Cell;
                float cz = (H - 1 - y) * Cell;

                var body = GameObject.CreatePrimitive(PrimitiveType.Cube);
                body.name = "Wall_" + y + "_" + x0 + "-" + x1;
                body.layer = wallLayer;
                body.transform.SetParent(walls.transform, false);
                body.transform.position = new Vector3(cx, WallH * 0.5f, cz);
                body.transform.localScale = new Vector3(len, WallH, Cell);
                body.GetComponent<Renderer>().sharedMaterial = matPlaster;

                AddTrim(body.transform, "Base", new Vector3(cx, 0.35f, cz), new Vector3(len + 0.12f, 0.7f, Cell + 0.12f), matWood);
                AddTrim(body.transform, "Beam", new Vector3(cx, WallH + 0.1f, cz), new Vector3(len + 0.4f, 0.45f, Cell + 0.4f), matWood);
            }
        }
    }

    static void AddTrim(Transform parent, string name, Vector3 worldPos, Vector3 size, Material mat)
    {
        var t = GameObject.CreatePrimitive(PrimitiveType.Cube);
        t.name = name;
        Object.DestroyImmediate(t.GetComponent<Collider>());
        t.transform.SetParent(parent.parent, false);
        t.transform.position = worldPos;
        t.transform.localScale = size;
        t.GetComponent<Renderer>().sharedMaterial = mat;
    }

    static void BuildExit(Vector2Int cell)
    {
        var root = new GameObject("ExitGate");
        root.transform.position = CellPos(cell.x, cell.y);

        // torii gate: two posts + two beams
        for (int s = -1; s <= 1; s += 2)
        {
            var post = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            post.name = "Post";
            Object.DestroyImmediate(post.GetComponent<Collider>());
            post.transform.SetParent(root.transform, false);
            post.transform.localPosition = new Vector3(s * 1.5f, 1.5f, 0f);
            post.transform.localScale = new Vector3(0.38f, 1.5f, 0.38f);
            post.GetComponent<Renderer>().sharedMaterial = matVermilion;
        }
        var beam1 = GameObject.CreatePrimitive(PrimitiveType.Cube);
        beam1.name = "BeamTop";
        Object.DestroyImmediate(beam1.GetComponent<Collider>());
        beam1.transform.SetParent(root.transform, false);
        beam1.transform.localPosition = new Vector3(0f, 3.2f, 0f);
        beam1.transform.localScale = new Vector3(4.2f, 0.32f, 0.5f);
        beam1.GetComponent<Renderer>().sharedMaterial = matVermilion;

        var beam2 = GameObject.CreatePrimitive(PrimitiveType.Cube);
        beam2.name = "BeamLow";
        Object.DestroyImmediate(beam2.GetComponent<Collider>());
        beam2.transform.SetParent(root.transform, false);
        beam2.transform.localPosition = new Vector3(0f, 2.6f, 0f);
        beam2.transform.localScale = new Vector3(3.3f, 0.22f, 0.3f);
        beam2.GetComponent<Renderer>().sharedMaterial = matVermilion;

        var glow = GameObject.CreatePrimitive(PrimitiveType.Cube);
        glow.name = "GoalGlow";
        Object.DestroyImmediate(glow.GetComponent<Collider>());
        glow.transform.SetParent(root.transform, false);
        glow.transform.localPosition = new Vector3(0f, 0.06f, 0f);
        glow.transform.localScale = new Vector3(Cell - 0.5f, 0.04f, Cell - 0.5f);
        glow.GetComponent<Renderer>().sharedMaterial = matGold;

        var light = new GameObject("GoalLight").AddComponent<Light>();
        light.transform.SetParent(root.transform, false);
        light.transform.localPosition = new Vector3(0f, 2.2f, 0f);
        light.type = LightType.Point;
        light.color = new Color(1f, 0.85f, 0.4f);
        light.intensity = 5f;
        light.range = 11f;

        var trigger = root.AddComponent<BoxCollider>();
        trigger.isTrigger = true;
        trigger.center = new Vector3(0f, 1.5f, 0f);
        trigger.size = new Vector3(Cell * 0.9f, 3f, Cell * 0.9f);
        root.AddComponent<ExitGoal>();
    }

    static void BuildCheckpoint(Transform parent, int index, Vector2Int triggerCell, Vector2Int spawnCell, float spawnYaw)
    {
        var root = new GameObject("Checkpoint_" + index);
        root.transform.SetParent(parent, false);
        root.transform.position = CellPos(triggerCell.x, triggerCell.y);

        var spawn = new GameObject("Spawn");
        spawn.transform.SetParent(root.transform, false);
        spawn.transform.SetPositionAndRotation(CellPos(spawnCell.x, spawnCell.y), Quaternion.Euler(0f, spawnYaw, 0f));

        // put the lantern post against a wall
        Vector3 side = Vector3.zero;
        int[] dx = { 1, -1, 0, 0 };
        int[] dz = { 0, 0, -1, 1 }; // map y grows southwards, so +dy => -z
        for (int i = 0; i < 4; i++)
        {
            if (IsWall(triggerCell.x + dx[i], triggerCell.y + (i == 2 ? 1 : i == 3 ? -1 : 0)))
            {
                side = new Vector3(dx[i], 0f, dz[i]) * 1.55f;
                break;
            }
        }

        var post = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
        post.name = "Post";
        Object.DestroyImmediate(post.GetComponent<Collider>());
        post.transform.SetParent(root.transform, false);
        post.transform.position = root.transform.position + side + Vector3.up * 0.9f;
        post.transform.localScale = new Vector3(0.16f, 0.9f, 0.16f);
        post.GetComponent<Renderer>().sharedMaterial = matPost;

        var lantern = GameObject.CreatePrimitive(PrimitiveType.Cube);
        lantern.name = "Lantern";
        Object.DestroyImmediate(lantern.GetComponent<Collider>());
        lantern.transform.SetParent(root.transform, false);
        lantern.transform.position = root.transform.position + side + Vector3.up * 2.1f;
        lantern.transform.localScale = new Vector3(0.6f, 0.75f, 0.6f);
        var lr = lantern.GetComponent<Renderer>();
        lr.sharedMaterial = matLantern;

        var light = new GameObject("LanternLight").AddComponent<Light>();
        light.transform.SetParent(root.transform, false);
        light.transform.position = lantern.transform.position + Vector3.up * 0.2f;
        light.type = LightType.Point;
        light.range = 10f;

        var box = root.AddComponent<BoxCollider>();
        box.isTrigger = true;
        box.center = new Vector3(0f, 1.5f, 0f);
        box.size = new Vector3(Cell * 0.9f, 3f, Cell * 0.9f);

        var cp = root.AddComponent<Checkpoint>();
        cp.spawnPoint = spawn.transform;
        cp.lanternLight = light;
        cp.lanternRenderer = lr;
    }

    static void BuildLanterns(Vector2Int startCell, Vector2Int exitCell)
    {
        var root = new GameObject("Lanterns");
        for (int y = 0; y < H; y++)
        {
            for (int x = 0; x < W; x++)
            {
                if (IsWall(x, y)) continue;
                if ((x * 7 + y * 13) % 9 != 0) continue;
                if ((x == startCell.x && y == startCell.y) || (x == exitCell.x && y == exitCell.y)) continue;

                var lamp = GameObject.CreatePrimitive(PrimitiveType.Sphere);
                lamp.name = "PaperLantern_" + x + "_" + y;
                Object.DestroyImmediate(lamp.GetComponent<Collider>());
                lamp.transform.SetParent(root.transform, false);
                lamp.transform.position = CellPos(x, y) + Vector3.up * 2.7f;
                lamp.transform.localScale = new Vector3(0.6f, 0.8f, 0.6f);
                lamp.GetComponent<Renderer>().sharedMaterial = matLantern;

                var light = lamp.AddComponent<Light>();
                light.type = LightType.Point;
                light.color = new Color(1f, 0.72f, 0.4f);
                light.intensity = 2.4f;
                light.range = 9f;
            }
        }
    }

    // ================================ characters =====================================

    static Transform BuildRex(Transform start)
    {
        var model = GameObject.Find("RexPlayer");
        var katana = GameObject.Find("Katana");
        var oldRoot = GameObject.Find("/Rex"); // root-level only (the model also contains a child called Rex)
        if (oldRoot != null)
        {
            if (katana != null) katana.transform.SetParent(null, true); // detach first so it survives
            if (model != null) { model.transform.SetParent(null, true); Object.DestroyImmediate(model); model = null; } // always start from a fresh model so arm poses don't stack
            if (katana != null) katana.transform.SetParent(null, true);
            Object.DestroyImmediate(oldRoot);
        }
        if (model == null)
            model = (GameObject)PrefabUtility.InstantiatePrefab(AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Character/RexPlayer.fbx"));
        model.name = "RexPlayer";

        if (katana == null)
            katana = (GameObject)PrefabUtility.InstantiatePrefab(AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Character/Katana/Katana.fbx"));
        var root = new GameObject("Rex");
        root.tag = "Player";
        root.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);

        var cc = root.AddComponent<CharacterController>();
        cc.height = 1.9f;
        cc.radius = 0.4f;
        cc.center = new Vector3(0f, 0.95f, 0f);
        cc.stepOffset = 0.2f;
        cc.skinWidth = 0.05f;

        PlaceModel(model.transform, root.transform);

        var controller = root.AddComponent<RexController>();
        controller.model = model.transform;

        // katana held in Rex's right hand, on a pivot so it can swing
        Transform hand = FindDeep(model.transform, "Hand_L");
        var pivot = new GameObject("KatanaPivot");
        pivot.transform.SetParent(model.transform, false);
        pivot.transform.position = hand != null ? hand.position : root.transform.position + Vector3.up;
        pivot.transform.rotation = root.transform.rotation;

        if (katana != null)
        {
            katana.transform.SetParent(null, true);
            katana.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
            katana.transform.localScale = Vector3.one;
            Bounds b = CombinedBounds(katana);
            Vector3 centerOffset = b.center - katana.transform.position; // sword centre relative to its pivot
            float pivotScale = pivot.transform.lossyScale.x;
            float swordLen = 1.7f;                                       // world units
            float s = swordLen / b.size.x / pivotScale;                  // local scale under the pivot

            katana.transform.SetParent(pivot.transform, false);
            katana.transform.localScale = Vector3.one * s;
            katana.transform.localRotation = Quaternion.Euler(0f, -90f, 0f); // long axis X -> forward Z
            Vector3 desiredCentre = new Vector3(0f, 0f, 0.3f * b.size.x * s);
            katana.transform.localPosition = desiredCentre - katana.transform.localRotation * (centerOffset * s);
            katana.name = "Katana";
        }

        var attack = root.AddComponent<RexAttack>();
        attack.rex = controller;
        attack.katana = pivot.transform;
        if (hand != null) pivot.AddComponent<BoneFollower>().bone = hand; // sword follows the hand while animating

        root.transform.SetPositionAndRotation(start.position, start.rotation);
        return root.transform;
    }

    static void BuildGuard(Transform guardsRoot, Transform wpRoot, GuardDef d)
    {
        var root = new GameObject(d.name);
        root.transform.SetParent(guardsRoot, false);
        root.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);

        var model = (GameObject)PrefabUtility.InstantiatePrefab(AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Enemies/DinoRex.fbx"));
        model.name = "Model";
        PlaceModel(model.transform, root.transform);

        var col = root.AddComponent<CapsuleCollider>();
        col.height = 1.9f;
        col.radius = 0.5f;
        col.center = new Vector3(0f, 0.95f, 0f);

        var p = root.AddComponent<Patroller>();
        p.mode = d.mode;
        p.viewDistance = d.view;
        p.viewAngle = 65f;
        p.obstructionMask = 1 << wallLayer;
        p.visualRoot = model.transform;
        p.scanAngle = d.scan;

        if (d.mode == PatrolMode.Patrol)
        {
            var agent = root.AddComponent<NavMeshAgent>();
            agent.radius = 0.45f;
            agent.height = 1.9f;
            agent.speed = d.speed;
            agent.angularSpeed = 240f;
            agent.acceleration = 10f;
            agent.stoppingDistance = 0.15f;
            agent.obstacleAvoidanceType = ObstacleAvoidanceType.NoObstacleAvoidance;

            p.moveSpeed = d.speed;
            p.waitAtWaypoint = d.wait;
            var pts = new List<Transform>();
            for (int i = 0; i < d.waypoints.Length; i++)
            {
                var wp = new GameObject(d.name + "_wp" + i).transform;
                wp.SetParent(wpRoot, false);
                wp.position = CellPos(d.waypoints[i].x, d.waypoints[i].y);
                pts.Add(wp);
            }
            p.waypoints = pts.ToArray();
        }

        // vision cone
        var cone = new GameObject("VisionCone");
        cone.transform.SetParent(root.transform, false);
        var mf = cone.AddComponent<MeshFilter>();
        var mr = cone.AddComponent<MeshRenderer>();
        mr.sharedMaterial = matCone;
        mr.shadowCastingMode = ShadowCastingMode.Off;
        mr.receiveShadows = false;
        p.coneFilter = mf;
        p.coneRenderer = mr;

        root.transform.SetPositionAndRotation(CellPos(d.cell.x, d.cell.y), Quaternion.Euler(0f, d.yaw, 0f));
    }

    /// <summary>Parents a dinosaur model, scales it, poses the T-pose arms forward and puts the feet on the ground.</summary>
    static void PlaceModel(Transform model, Transform parent)
    {
        model.SetParent(parent, false);
        model.localPosition = Vector3.zero;
        model.localRotation = Quaternion.identity;
        model.localScale = Vector3.one * ModelScale;

        PoseArm(FindDeep(model, "Arm_L"), FindDeep(model, "ForeArm_L"), -55f, -30f);
        PoseArm(FindDeep(model, "Arm_R"), FindDeep(model, "ForeArm_R"), 55f, 30f);

        Transform hipsT = FindDeep(model, "Hips");
        Transform heelL = FindDeep(model, "Heel_L");
        Transform heelR = FindDeep(model, "Heel_R");
        if (hipsT != null && heelL != null && heelR != null)
        {
            float minY = Mathf.Min(heelL.position.y, heelR.position.y);
            Vector3 shift = new Vector3(parent.position.x - hipsT.position.x, parent.position.y - minY, parent.position.z - hipsT.position.z);
            model.position += shift;
        }
    }

    static void PoseArm(Transform arm, Transform foreArm, float armYaw, float foreArmYaw)
    {
        if (arm != null) arm.rotation = Quaternion.AngleAxis(armYaw, Vector3.up) * arm.rotation;
        if (foreArm != null) foreArm.rotation = Quaternion.AngleAxis(foreArmYaw, Vector3.up) * foreArm.rotation;
    }

    // ============================ camera / light / HUD ===============================

    static Camera SetupCameraAndLighting(Transform rex, Transform start)
    {
        var cam = Camera.main;
        var follow = cam.GetComponent<CameraFollow>();
        if (follow == null) follow = cam.gameObject.AddComponent<CameraFollow>();
        follow.target = rex;
        follow.offset = new Vector3(0f, 17f, -7.5f);
        cam.clearFlags = CameraClearFlags.SolidColor;
        cam.backgroundColor = new Color(0.03f, 0.03f, 0.08f);
        cam.fieldOfView = 55f;
        cam.farClipPlane = 120f;
        cam.transform.position = start.position + follow.offset;
        cam.transform.rotation = Quaternion.LookRotation(-follow.offset.normalized, Vector3.up);

        var sun = Object.FindFirstObjectByType<Light>(FindObjectsInactive.Exclude);
        foreach (var l in Object.FindObjectsByType<Light>(FindObjectsSortMode.None))
            if (l.type == LightType.Directional) sun = l;
        if (sun != null && sun.type == LightType.Directional)
        {
            sun.color = new Color(0.55f, 0.62f, 0.95f);
            sun.intensity = 1.3f;
            sun.transform.rotation = Quaternion.Euler(55f, -30f, 0f);
            sun.shadows = LightShadows.Soft;
        }

        RenderSettings.ambientMode = AmbientMode.Flat;
        RenderSettings.ambientLight = new Color(0.3f, 0.32f, 0.5f);
        RenderSettings.fog = true;
        RenderSettings.fogMode = FogMode.Exponential;
        RenderSettings.fogColor = new Color(0.04f, 0.04f, 0.09f);
        RenderSettings.fogDensity = 0.008f;
        return cam;
    }

    static Text BuildHud()
    {
        var canvasGo = new GameObject("HUD");
        var canvas = canvasGo.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        var scaler = canvasGo.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        scaler.matchWidthOrHeight = 0.5f;

        var message = MakeText(canvasGo.transform, "Message", "", 56, TextAnchor.UpperCenter,
            new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -110f), new Vector2(1500f, 260f));
        MakeText(canvasGo.transform, "Hint", "WASD / Arrows: Move     Shift: Sneak (guards see less far)     Space: Strike a guard from behind", 28, TextAnchor.LowerLeft,
            new Vector2(0f, 0f), new Vector2(0f, 0f), new Vector2(0f, 0f), new Vector2(40f, 28f), new Vector2(1840f, 60f));
        return message;
    }

    static Text MakeText(Transform parent, string name, string content, int size, TextAnchor align,
        Vector2 anchorMin, Vector2 anchorMax, Vector2 pivot, Vector2 pos, Vector2 sizeDelta)
    {
        var go = new GameObject(name);
        go.transform.SetParent(parent, false);
        var rt = go.AddComponent<RectTransform>();
        rt.anchorMin = anchorMin;
        rt.anchorMax = anchorMax;
        rt.pivot = pivot;
        rt.anchoredPosition = pos;
        rt.sizeDelta = sizeDelta;

        var t = go.AddComponent<Text>();
        t.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        t.fontSize = size;
        t.alignment = align;
        t.color = new Color(1f, 0.96f, 0.85f);
        t.text = content;
        t.raycastTarget = false;
        t.horizontalOverflow = HorizontalWrapMode.Overflow;

        var outline = go.AddComponent<Outline>();
        outline.effectColor = new Color(0f, 0f, 0f, 0.9f);
        outline.effectDistance = new Vector2(2f, -2f);
        return t;
    }

    // ================================= helpers =======================================

    static void MakeMaterials()
    {
        matPlaster = MakeLit("CastlePlaster", new Color(0.80f, 0.76f, 0.66f), 0.1f);
        matWood = MakeLit("CastleWood", new Color(0.20f, 0.12f, 0.08f), 0.25f);
        matPost = MakeLit("CastlePost", new Color(0.25f, 0.15f, 0.09f), 0.2f);
        matTatamiA = MakeLit("TatamiA", new Color(0.62f, 0.58f, 0.36f), 0.05f);
        matTatamiB = MakeLit("TatamiB", new Color(0.55f, 0.52f, 0.32f), 0.05f);
        matVermilion = MakeLit("Vermilion", new Color(0.72f, 0.12f, 0.08f), 0.3f);
        matLog = MakeLit("NinjutsuLog", new Color(0.36f, 0.22f, 0.11f), 0.1f);
        matLantern = MakeLit("PaperLantern", new Color(1f, 0.8f, 0.5f), 0.1f, new Color(1f, 0.65f, 0.3f) * 1.6f);
        matGold = MakeLit("GoalGlow", new Color(1f, 0.85f, 0.35f), 0.2f, new Color(1f, 0.8f, 0.25f) * 1.5f);
        matCone = MakeTransparent("VisionCone", "Universal Render Pipeline/Unlit", new Color(1f, 0.8f, 0.2f, 0.28f), null);
        var tex = AssetDatabase.GetBuiltinExtraResource<Texture2D>("Default-Particle.psd");
        matPoof = MakeTransparent("PoofSmoke", "Universal Render Pipeline/Particles/Unlit", Color.white, tex);
    }

    static Material MakeLit(string name, Color color, float smoothness, Color? emission = null)
    {
        string path = "Assets/Materials/" + name + ".mat";
        var m = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (m == null)
        {
            m = new Material(Shader.Find("Universal Render Pipeline/Lit"));
            AssetDatabase.CreateAsset(m, path);
        }
        m.SetColor("_BaseColor", color);
        m.SetFloat("_Smoothness", smoothness);
        m.SetFloat("_Metallic", 0f);
        if (emission.HasValue)
        {
            m.EnableKeyword("_EMISSION");
            m.SetColor("_EmissionColor", emission.Value);
            m.globalIlluminationFlags = MaterialGlobalIlluminationFlags.None;
        }
        EditorUtility.SetDirty(m);
        return m;
    }

    static Material MakeTransparent(string name, string shaderName, Color color, Texture tex)
    {
        string path = "Assets/Materials/" + name + ".mat";
        var m = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (m == null)
        {
            m = new Material(Shader.Find(shaderName));
            AssetDatabase.CreateAsset(m, path);
        }
        m.SetFloat("_Surface", 1f);
        m.SetFloat("_Blend", 0f);
        m.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
        m.SetFloat("_DstBlend", (float)BlendMode.OneMinusSrcAlpha);
        m.SetFloat("_SrcBlendAlpha", (float)BlendMode.One);
        m.SetFloat("_DstBlendAlpha", (float)BlendMode.OneMinusSrcAlpha);
        m.SetFloat("_ZWrite", 0f);
        m.SetFloat("_Cull", 0f);
        m.SetOverrideTag("RenderType", "Transparent");
        m.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
        m.renderQueue = (int)RenderQueue.Transparent;
        m.SetColor("_BaseColor", color);
        if (tex != null) m.SetTexture("_BaseMap", tex);
        EditorUtility.SetDirty(m);
        return m;
    }

    static int EnsureLayer(string name)
    {
        var tm = new SerializedObject(AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/TagManager.asset")[0]);
        var layers = tm.FindProperty("layers");
        for (int i = 8; i < 32; i++)
            if (layers.GetArrayElementAtIndex(i).stringValue == name) return i;
        for (int i = 8; i < 32; i++)
        {
            var p = layers.GetArrayElementAtIndex(i);
            if (string.IsNullOrEmpty(p.stringValue))
            {
                p.stringValue = name;
                tm.ApplyModifiedProperties();
                return i;
            }
        }
        return 0;
    }

    static void EnsureFolder(string path)
    {
        if (AssetDatabase.IsValidFolder(path)) return;
        string parent = System.IO.Path.GetDirectoryName(path).Replace('\\', '/');
        EnsureFolder(parent);
        AssetDatabase.CreateFolder(parent, System.IO.Path.GetFileName(path));
    }

    static void DestroyByName(string name)
    {
        GameObject go;
        while ((go = GameObject.Find(name)) != null) Object.DestroyImmediate(go);
    }

    static Vector2Int Find(char c)
    {
        for (int y = 0; y < H; y++)
            for (int x = 0; x < W; x++)
                if (Map[y][x] == c) return new Vector2Int(x, y);
        return Vector2Int.zero;
    }

    static Transform FindDeep(Transform root, string name)
    {
        foreach (var t in root.GetComponentsInChildren<Transform>(true))
            if (t.name == name) return t;
        return null;
    }

    static Bounds CombinedBounds(GameObject go)
    {
        var rs = go.GetComponentsInChildren<Renderer>();
        var b = rs[0].bounds;
        for (int i = 1; i < rs.Length; i++) b.Encapsulate(rs[i].bounds);
        return b;
    }
}
