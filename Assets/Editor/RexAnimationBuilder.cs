using System.Collections.Generic;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;

/// <summary>
/// Bakes Rex's Idle / Walk / Sneak / Attack clips and the guards' Idle / Walk / Defeat clips.
/// The models ship without animation, so each clip is built by posing the real skeleton
/// (forward kinematics) once per frame and recording the bones. Baking runs on temporary
/// copies of the Player and Guard prefabs, so the scene is never touched.
/// Also computes where the katana sits in Rex's hand and stores that on the prefab's BoneFollower.
/// Menu: Tools > Zen Castle > Build Animations.
/// </summary>
public static class RexAnimationBuilder
{
    const string RexFolder = "Assets/Character/Animations";
    const string DinoFolder = "Assets/Enemies/Animations";
    const string RexControllerPath = "Assets/Character/RexAnimator.controller";
    const string DinoControllerPath = "Assets/Enemies/DinoAnimator.controller";
    const string UpperBodyMaskPath = "Assets/Character/RexUpperBody.mask";
    const string PlayerPrefabPath = "Assets/Character/Player.prefab";
    const string GuardPrefabPath = "Assets/Enemies/Guard_Patrol.prefab";

    // How far the arms hang out from the T-pose, in degrees below horizontal. Measured against the body mesh:
    // 55+ touches the wide belly, 40-45 leaves about 4-6 cm of air.
    const float RestLower = 44f;

    // The eyelid bones sit closed in the bind pose, so the Blink layer opens them and blinks back to the bind pose.
    const float EyeOpenUpper = 75f;
    const float EyeOpenLower = 22f;
    static readonly string[] LidNames = { "UpperEyeLid_L", "UpperEyeLid_R", "LowerEyeLid_L", "LowerEyeLid_R" };

    // Prone pose found by SolveDefeat so the head and hands rest on the floor instead of sinking into it.
    static float dfYaw = 40f, dfTilt = 40f, dfFore = 20f, dfNeck = -20f;

    // Ninjutsu seal arm angles (see SolveSeal): elbows out from the body, forearms up, hands together in front of the face.
    static float sealLower = 18f, sealSwing = 62f, sealElbow = -10f, sealForeUp = 49f, sealYaw = 50f, sealWrist = 65f, sealUpperYaw = 69f;

    enum Kind { Idle, Walk, Sneak, Attack, Defeat, Scared, Ninjutsu }

    static readonly string[] FingerNames =
    {
        "IndexFinger1", "IndexFinger2", "IndexFinger3",
        "MiddleFinger1", "MiddleFinger2", "MiddleFinger3",
        "RingFinger1", "RingFinger2", "RingFinger3",
        "Thumb1", "Thumb2", "Thumb3"
    };

    // parents first, so rotations stack like a real skeleton
    static readonly string[] KeyedBones = MakeKeyedBones();
    static readonly string[] TailBones = { "Tail", "Tail1", "Tail2", "Tail3", "Tail4", "Tail5", "Tail6", "Tail7" };
    static readonly string[] FootPoints = { "Heel_L", "Heel_R", "MiddleToe3_L", "MiddleToe3_R" };

    static string[] MakeKeyedBones()
    {
        var list = new List<string>
        {
            "Hips", "Spine", "Chest", "Neck", "Head",
            "Shoulder_L", "Arm_L", "ForeArm_L", "Hand_L",
            "Shoulder_R", "Arm_R", "ForeArm_R", "Hand_R",
            "Thigh_L", "Leg_L", "Foot_L", "Thigh_R", "Leg_R", "Foot_R",
            "Tail", "Tail1", "Tail2", "Tail3", "Tail4", "Tail5", "Tail6", "Tail7"
        };
        foreach (var sfx in new[] { "_L", "_R" })
            foreach (var f in FingerNames) list.Add(f + sfx);
        return list.ToArray();
    }

    [MenuItem("Tools/Zen Castle/Build Animations")]
    public static void BakeAndAssign()
    {
        EnsureFolder(RexFolder);
        EnsureFolder(DinoFolder);

        Transform rexModel, dinoModel;
        var rexTmp = SpawnTemp(PlayerPrefabPath, "RexPlayer", out rexModel);
        var dinoTmp = SpawnTemp(GuardPrefabPath, "DinoModel", out dinoModel);
        if (rexModel == null || dinoModel == null)
        {
            Debug.LogError("Build Animations: could not find RexPlayer in Player.prefab or DinoModel in Guard_Patrol.prefab.");
            if (rexTmp != null) Object.DestroyImmediate(rexTmp);
            if (dinoTmp != null) Object.DestroyImmediate(dinoTmp);
            return;
        }

        Vector3 katanaPos; Quaternion katanaRot;
        try
        {
            // ----- Rex (holds the katana in Hand_L) -----
            var rexIdle = Bake(rexModel, RexFolder + "/Rex_Idle.anim", Kind.Idle, 2.4f, 0f, 0f, true, 24, true);
            var rexWalk = Bake(rexModel, RexFolder + "/Rex_Walk.anim", Kind.Walk, 0.65f, 30f, 42f, true, 24, true);
            var rexSneak = Bake(rexModel, RexFolder + "/Rex_Sneak.anim", Kind.Sneak, 1.0f, 10f, 22f, true, 24, true);
            var rexAttack = Bake(rexModel, RexFolder + "/Rex_Attack.anim", Kind.Attack, 0.6f, 0f, 0f, false, 36, true);
            var rexScared = Bake(rexModel, RexFolder + "/Rex_Scared.anim", Kind.Scared, 0.9f, 0f, 0f, false, 36, true);
            var rexSeal = Bake(rexModel, RexFolder + "/Rex_Ninjutsu.anim", Kind.Ninjutsu, 0.8f, 0f, 0f, true, 24, false);
            var mask = BuildUpperBodyMask(rexModel);
            var rexBlink = BakeBlink(rexModel, RexFolder + "/Rex_Blink.anim");
            var rexEyes = BuildEyeMask(rexModel, "Assets/Character/EyeLids.mask");
            SetupRexController(rexIdle, rexWalk, rexSneak, rexAttack, rexScared, rexSeal, mask, rexBlink, rexEyes);
            ComputeKatanaOffset(rexModel, out katanaPos, out katanaRot);

            // ----- guards -----
            var dinoIdle = Bake(dinoModel, DinoFolder + "/Dino_Idle.anim", Kind.Idle, 2.6f, 0f, 0f, true, 24, false);
            var dinoWalk = Bake(dinoModel, DinoFolder + "/Dino_Walk.anim", Kind.Walk, 0.9f, 26f, 36f, true, 24, false);
            SolveDefeat(dinoModel);
            var dinoDefeat = Bake(dinoModel, DinoFolder + "/Dino_Defeat.anim", Kind.Defeat, 1.2f, 0f, 0f, false, 36, false);
            var dinoBlink = BakeBlink(dinoModel, DinoFolder + "/Dino_Blink.anim");
            var dinoEyes = BuildEyeMask(dinoModel, "Assets/Enemies/EyeLids.mask");
            SetupDinoController(dinoIdle, dinoWalk, dinoDefeat, dinoBlink, dinoEyes);
        }
        finally
        {
            Object.DestroyImmediate(rexTmp);
            Object.DestroyImmediate(dinoTmp);
        }

        ApplyKatanaOffset(katanaPos, katanaRot);
        AssetDatabase.SaveAssets();
        Debug.Log("Animations built: Rex (Idle/Walk/Sneak/Attack) and guards (Idle/Walk/Defeat).");
    }

    static GameObject SpawnTemp(string prefabPath, string modelName, out Transform model)
    {
        model = null;
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
        if (prefab == null) return null;
        var go = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
        go.transform.position = new Vector3(500f, 0f, 500f);
        go.name = "__AnimBakeTemp";
        model = go.transform.Find(modelName);
        return go;
    }

    // ============================== skeleton rig =====================================

    class Rig
    {
        public readonly Transform model;
        public readonly Dictionary<string, Transform> bone = new Dictionary<string, Transform>();
        readonly List<Transform> feet = new List<Transform>();
        readonly Dictionary<Transform, Vector3> basePos = new Dictionary<Transform, Vector3>();
        readonly Dictionary<Transform, Quaternion> baseRot = new Dictionary<Transform, Quaternion>();
        readonly Dictionary<Transform, Quaternion> baseWorldRot = new Dictionary<Transform, Quaternion>();
        public readonly Vector3 right, up, forward;
        public readonly Vector3 hipsBaseWorld;
        readonly float baseLow;
        readonly Dictionary<string, Transform> lid = new Dictionary<string, Transform>();
        readonly Dictionary<Transform, Vector3> baseWorldPos = new Dictionary<Transform, Vector3>();
        Vector3 lidAxisL, lidAxisR;

        public Rig(Transform model)
        {
            this.model = model;
            right = model.right;
            up = Vector3.up;
            forward = model.forward;

            foreach (var n in KeyedBones)
            {
                var t = FindDeep(model, n);
                if (t == null) continue;
                bone[n] = t;
                basePos[t] = t.localPosition;
                baseRot[t] = t.localRotation;
                baseWorldRot[t] = t.rotation;
                baseWorldPos[t] = t.position;
            }
            foreach (var n in FootPoints)
            {
                var t = FindDeep(model, n);
                if (t != null) feet.Add(t);
            }
            foreach (var ln in LidNames)
            {
                var lt = FindDeep(model, ln);
                if (lt == null) continue;
                lid[ln] = lt;
                basePos[lt] = lt.localPosition;
                baseRot[lt] = lt.localRotation;
                baseWorldRot[lt] = lt.rotation;
            }
            if (lid.ContainsKey("UpperEyeLid_L")) lidAxisL = lid["UpperEyeLid_L"].right;
            if (lid.ContainsKey("UpperEyeLid_R")) lidAxisR = lid["UpperEyeLid_R"].right;
            hipsBaseWorld = bone["Hips"].position;
            baseLow = Low();
        }

        public void Restore()
        {
            foreach (var kv in basePos) kv.Key.localPosition = kv.Value;
            foreach (var kv in baseRot) kv.Key.localRotation = kv.Value;
        }

        /// <summary>Rotate about a world axis (apply parents before children).</summary>
        public void Rot(string name, Vector3 axis, float degrees)
        {
            Transform t;
            if (!bone.TryGetValue(name, out t)) return;
            t.rotation = Quaternion.AngleAxis(degrees, axis) * t.rotation;
        }

        /// <summary>Hinge about an axis given in the bind pose's world space, kept in the bone's own space (for finger curls).</summary>
        public void Hinge(string name, Vector3 bindWorldAxis, float degrees)
        {
            Transform t;
            if (!bone.TryGetValue(name, out t)) return;
            Vector3 local = Quaternion.Inverse(baseWorldRot[t]) * bindWorldAxis;
            t.localRotation = t.localRotation * Quaternion.AngleAxis(degrees, local);
        }

        public Quaternion LidRot(string n)
        {
            Transform t;
            return lid.TryGetValue(n, out t) ? t.localRotation : Quaternion.identity;
        }

        /// <summary>0 = closed (bind pose), 1 = fully open. Both lids rotate about the upper lid's hinge axis.</summary>
        public void Eyes(float open)
        {
            for (int side = 0; side < 2; side++)
            {
                string s = side == 0 ? "_L" : "_R";
                Vector3 axis = side == 0 ? lidAxisL : lidAxisR;
                HingeAny("UpperEyeLid" + s, axis, -EyeOpenUpper * open);
                HingeAny("LowerEyeLid" + s, axis, EyeOpenLower * open);
            }
        }

        /// <summary>Axis (bind pose, world space) that folds the thumb toward the palm.</summary>
        public Vector3 ThumbAxis(string sfx)
        {
            Transform a, b;
            if (!bone.TryGetValue("Thumb1" + sfx, out a) || !bone.TryGetValue("Thumb3" + sfx, out b)) return forward;
            Vector3 d = (baseWorldPos[b] - baseWorldPos[a]).normalized;
            return Vector3.Cross(d, Vector3.down);
        }

        public void HingeAny(string name, Vector3 bindWorldAxis, float degrees)
        {
            Transform t;
            if (!bone.TryGetValue(name, out t) && !lid.TryGetValue(name, out t)) return;
            Vector3 local = Quaternion.Inverse(baseWorldRot[t]) * bindWorldAxis;
            t.localRotation = t.localRotation * Quaternion.AngleAxis(degrees, local);
        }

        float Low()
        {
            float low = float.MaxValue;
            foreach (var f in feet) low = Mathf.Min(low, f.position.y);
            return low;
        }

        /// <summary>Moves the hips so the lowest foot point touches the floor line again.</summary>
        public void Ground(float extraUp)
        {
            Transform hips;
            if (!bone.TryGetValue("Hips", out hips)) return;
            hips.position += Vector3.up * ((baseLow - Low()) + extraUp);
        }
    }

    // ============================ mesh ground probe ==================================

    /// <summary>Skins the body meshes by hand so we can find the lowest point of the head, the arms and everything else.</summary>
    class Probe
    {
        class Part
        {
            public Vector3[] verts; public BoneWeight[] bw; public Matrix4x4[] bind; public Transform[] bones; public byte[] group;
        }

        readonly List<Part> parts = new List<Part>();

        public Probe(Transform model)
        {
            foreach (var smr in model.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                var mesh = smr.sharedMesh;
                if (mesh == null) continue;
                var p = new Part { verts = mesh.vertices, bw = mesh.boneWeights, bind = mesh.bindposes, bones = smr.bones };
                p.group = new byte[p.verts.Length];
                for (int i = 0; i < p.verts.Length; i++)
                {
                    var b = p.bones[p.bw[i].boneIndex0];
                    string n = b != null ? b.name : "";
                    byte g = 2;
                    if (n.Contains("Head") || n.Contains("Jaw") || n.Contains("Eye")) g = 0;
                    else if (!n.Contains("Toe") && (n.Contains("Arm") || n.Contains("Hand") || n.Contains("Finger") || n.Contains("Thumb") || n.Contains("Shoulder"))) g = 1;
                    p.group[i] = g;
                }
                parts.Add(p);
            }
        }

        static float Y(Matrix4x4 m, Vector3 v) { return m.m10 * v.x + m.m11 * v.y + m.m12 * v.z + m.m13; }

        /// <summary>Lowest world Y of [head, arms/hands, everything else].</summary>
        public float[] MinY()
        {
            var min = new float[] { float.MaxValue, float.MaxValue, float.MaxValue };
            foreach (var p in parts)
            {
                var bm = new Matrix4x4[p.bones.Length];
                for (int i = 0; i < bm.Length; i++)
                    bm[i] = p.bones[i] != null ? p.bones[i].localToWorldMatrix * p.bind[i] : Matrix4x4.identity;
                for (int v = 0; v < p.verts.Length; v++)
                {
                    var w = p.bw[v];
                    float y = w.weight0 * Y(bm[w.boneIndex0], p.verts[v]);
                    if (w.weight1 > 0f) y += w.weight1 * Y(bm[w.boneIndex1], p.verts[v]);
                    if (w.weight2 > 0f) y += w.weight2 * Y(bm[w.boneIndex2], p.verts[v]);
                    if (w.weight3 > 0f) y += w.weight3 * Y(bm[w.boneIndex3], p.verts[v]);
                    int g = p.group[v];
                    if (y < min[g]) min[g] = y;
                }
            }
            return min;
        }
    }

    /// <summary>Moves the hips up or down so the lowest point of the whole mesh just touches the floor.</summary>
    static void GroundMesh(Rig r, Probe probe, float clearance)
    {
        var m = probe.MinY();
        float low = Mathf.Min(m[0], Mathf.Min(m[1], m[2]));
        r.bone["Hips"].position += Vector3.up * (clearance - low);
    }

    /// <summary>Searches the prone arm/head angles so the head and both hands rest on the floor at the end of the fall.</summary>
    static void SolveDefeat(Transform model)
    {
        var rig = new Rig(model);
        var probe = new Probe(model);
        float best = float.MaxValue;
        float bYaw = dfYaw, bTilt = dfTilt, bFore = dfFore, bNeck = dfNeck;
        foreach (float yaw in new float[] { 20f, 40f, 60f, 80f })
        foreach (float tilt in new float[] { 0f, 20f, 40f, 60f, 80f })
        foreach (float fore in new float[] { -30f, -10f, 10f, 30f, 50f, 70f })
        foreach (float neck in new float[] { -40f, -20f, 0f, 20f, 40f })
        {
            dfYaw = yaw; dfTilt = tilt; dfFore = fore; dfNeck = neck;
            rig.Restore();
            PoseDefeat(rig, 1f);
            GroundMesh(rig, probe, 0.005f);
            var m = probe.MinY();
            float low = Mathf.Min(m[0], Mathf.Min(m[1], m[2]));
            // head and hands should both be resting (within a hair of the lowest point), arms angled forward like a natural sprawl
            float cost = (m[0] - low) + (m[1] - low) + 0.0004f * Mathf.Abs(yaw - 45f);
            if (cost < best) { best = cost; bYaw = yaw; bTilt = tilt; bFore = fore; bNeck = neck; }
        }
        rig.Restore();
        dfYaw = bYaw; dfTilt = bTilt; dfFore = bFore; dfNeck = bNeck;
        Debug.Log("Defeat pose solved: armYaw=" + bYaw + " armTilt=" + bTilt + " forearmTilt=" + bFore + " neck=" + bNeck + " (cost " + best.ToString("F3") + ")");
    }

    // ================================== blinking =====================================

    static AnimationClip BakeBlink(Transform model, string assetPath)
    {
        const float length = 4.2f;
        const int frames = 126;
        var rig = new Rig(model);
        var rots = new Dictionary<string, Quaternion[]>();
        foreach (var n in LidNames) rots[n] = new Quaternion[frames + 1];
        float[] centers = { 1.9f, 3.5f, 3.78f };   // one single blink, then a quick double blink
        for (int i = 0; i <= frames; i++)
        {
            rig.Restore();
            float t = length * i / frames;
            float closed = 0f;
            foreach (float c in centers) closed = Mathf.Max(closed, Mathf.Clamp01((0.11f - Mathf.Abs(t - c)) / 0.05f));
            rig.Eyes(1f - closed);
            foreach (var n in LidNames) rots[n][i] = rig.LidRot(n);
        }
        rig.Restore();

        var clip = AssetDatabase.LoadAssetAtPath<AnimationClip>(assetPath);
        if (clip != null)
        {
            foreach (var b in AnimationUtility.GetCurveBindings(clip)) AnimationUtility.SetEditorCurve(clip, b, null);
        }
        else
        {
            clip = new AnimationClip { frameRate = 30f, name = System.IO.Path.GetFileNameWithoutExtension(assetPath) };
            AssetDatabase.CreateAsset(clip, assetPath);
        }
        foreach (var n in LidNames)
        {
            var tr = FindDeep(model, n);
            if (tr == null) continue;
            string path = AnimationUtility.CalculateTransformPath(tr, model);
            var q = rots[n];
            SetCurves(clip, path, "m_LocalRotation", length, frames, i => q[i].x, i => q[i].y, i => q[i].z, i => q[i].w);
        }
        clip.EnsureQuaternionContinuity();
        var settings = AnimationUtility.GetAnimationClipSettings(clip);
        settings.loopTime = true;
        AnimationUtility.SetAnimationClipSettings(clip, settings);
        EditorUtility.SetDirty(clip);
        return clip;
    }

    static AvatarMask BuildEyeMask(Transform model, string maskPath)
    {
        var mask = AssetDatabase.LoadAssetAtPath<AvatarMask>(maskPath);
        if (mask == null)
        {
            mask = new AvatarMask();
            AssetDatabase.CreateAsset(mask, maskPath);
        }
        var lids = new List<Transform>();
        foreach (var n in LidNames) { var t = FindDeep(model, n); if (t != null) lids.Add(t); }
        var all = model.GetComponentsInChildren<Transform>(true);
        mask.transformCount = all.Length;
        for (int i = 0; i < all.Length; i++)
        {
            string path = all[i] == model ? "" : AnimationUtility.CalculateTransformPath(all[i], model);
            mask.SetTransformPath(i, path);
            bool active = false;
            if (all[i] != model) foreach (var l in lids) if (IsUnder(all[i], l, model)) { active = true; break; }
            mask.SetTransformActive(i, active);
        }
        EditorUtility.SetDirty(mask);
        return mask;
    }

    static void AddBlinkLayer(AnimatorController ctrl, AnimationClip blink, AvatarMask eyeMask)
    {
        for (int i = ctrl.layers.Length - 1; i >= 1; i--)
            if (ctrl.layers[i].name == "Blink") ctrl.RemoveLayer(i);
        ctrl.AddLayer("Blink");
        var layers = ctrl.layers;
        int idx = layers.Length - 1;
        layers[idx].defaultWeight = 1f;
        layers[idx].blendingMode = AnimatorLayerBlendingMode.Override;
        layers[idx].avatarMask = eyeMask;
        ctrl.layers = layers;
        var sm = ctrl.layers[idx].stateMachine;
        var st = sm.AddState("Blink");
        st.motion = blink;
        sm.defaultState = st;
    }

    // ================================== poses ========================================

    static float S(float a, float b, float x)
    {
        x = Mathf.Clamp01((x - a) / (b - a));
        return x * x * (3f - 2f * x);
    }

    /// <summary>t = phase in radians for looping kinds, 0..1 progress for Attack/Defeat.</summary>
    static void Pose(Rig r, Kind kind, float t, float A, float K, bool grip)
    {
        float elbowL = grip ? 40f : 16f;
        float elbowR = grip ? 16f : 16f;
        switch (kind)
        {
            case Kind.Idle:
                r.Rot("Chest", r.right, 1.4f * Mathf.Sin(t));
                r.Rot("Head", r.right, -1.8f * Mathf.Sin(t + 0.7f));
                r.Rot("Hips", r.forward, 0.8f * Mathf.Sin(t));
                for (int i = 0; i < TailBones.Length; i++)
                    r.Rot(TailBones[i], r.up, 5f * Mathf.Sin(t - 0.6f * i));
                Arms(r, 1.5f * Mathf.Sin(t), elbowL + 1.5f * Mathf.Sin(t), 1.5f * Mathf.Sin(t + 0.5f), elbowR, grip, 78f);
                break;
            case Kind.Walk:
                Locomotion(r, t, A, K, 0f, 0f, 4f, 0f, -4f, 4f, 0f);
                Arms(r, (grip ? 5f : 14f) * Mathf.Sin(t), elbowL, (grip ? 14f : 14f) * Mathf.Sin(t + Mathf.PI), elbowR, grip, 78f);
                break;
            case Kind.Sneak:
                Locomotion(r, t, A, K, -42f, 72f, 30f, -10f, -22f, 2f, 12f);
                Arms(r, (grip ? 3f : 6f) * Mathf.Sin(t), grip ? 52f : 26f, 6f * Mathf.Sin(t + Mathf.PI), 26f, grip, 72f);
                break;
            case Kind.Attack:
                PoseAttack(r, t);
                break;
            case Kind.Defeat:
                PoseDefeat(r, t);
                break;
            case Kind.Scared:
                PoseScared(r, t);
                break;
            case Kind.Ninjutsu:
                PoseNinjutsu(r, t);
                break;
        }
    }

    // thigh/knee/foot swing about the character's lateral axis, positive = foot moves backwards
    static void Locomotion(Rig r, float ph, float A, float K, float baseThigh, float baseKnee,
                           float chest, float neck, float head, float twist, float tailPitch)
    {
        for (int side = 0; side < 2; side++)
        {
            string sfx = side == 0 ? "_L" : "_R";
            float p = ph + side * Mathf.PI;
            float thigh = baseThigh + A * Mathf.Sin(p);
            float knee = baseKnee + K * Mathf.Max(0f, -Mathf.Cos(p));   // knee folds while the leg swings forward
            float foot = -(thigh + knee) * 0.9f;                         // keep the foot roughly flat
            r.Rot("Thigh" + sfx, r.right, thigh);
            r.Rot("Leg" + sfx, r.right, knee);
            r.Rot("Foot" + sfx, r.right, foot);
        }

        r.Rot("Hips", r.up, -twist * Mathf.Sin(ph));
        r.Rot("Hips", r.forward, 2.5f * Mathf.Sin(ph));
        r.Rot("Chest", r.up, twist * 0.8f * Mathf.Sin(ph));
        r.Rot("Chest", r.right, chest + 1.5f * Mathf.Sin(2f * ph));
        r.Rot("Neck", r.right, neck);
        r.Rot("Head", r.right, head - 1.5f * Mathf.Sin(2f * ph + 0.5f));

        r.Rot("Tail", r.right, tailPitch);
        for (int i = 0; i < TailBones.Length; i++)
            r.Rot(TailBones[i], r.up, 7f * Mathf.Sin(ph - 0.55f * i));
    }

    /// <summary>
    /// Arms hang down at the sides with a soft elbow and curled fingers.
    /// swing = degrees the arm swings forward (negative = back), elbow = forearm bend forward.
    /// grip = the left-bone hand (Hand_L) closes tightly around the katana grip.
    /// </summary>
    static void Arms(Rig r, float swingL, float elbowL, float swingR, float elbowR, bool grip, float lower)
    {
        ArmsW(r, swingL, elbowL, swingR, elbowR, grip, lower, 0f);
    }

    /// <summary>Same as Arms, plus a wrist rotation (degrees about the lateral axis) on the katana hand.</summary>
static void ArmsW(Rig r, float swingL, float elbowL, float swingR, float elbowR, bool grip, float lower, float wristL,
                      float relaxedCurl = 0.55f, float yaw = 0f, float tilt = 0f, float foreTilt = 0f)
    {
        lower = RestLower + (lower - 78f);   // arms hang out and down, clear of the wide belly and thighs
        for (int side = 0; side < 2; side++)
        {
            string s = side == 0 ? "_L" : "_R";
            float sgn = side == 0 ? -1f : 1f;       // lowering/curling direction about the forward axis
            float swing = side == 0 ? swingL : swingR;
            float elbow = side == 0 ? elbowL : elbowR;
            float c = (grip && side == 0) ? 1f : relaxedCurl;

            r.Rot("Arm" + s, r.forward, sgn * lower);
            r.Rot("Arm" + s, -r.right, swing);
            if (Mathf.Abs(yaw) > 0.01f) r.Rot("Arm" + s, r.up, sgn * yaw);                 // sweep the arm forward (prone pose)
            if (Mathf.Abs(tilt) > 0.01f)
            {
                Vector3 d = (r.bone["ForeArm" + s].position - r.bone["Arm" + s].position).normalized;
                r.Rot("Arm" + s, Vector3.Cross(d, Vector3.down), tilt);                     // toward the ground
            }
            r.Rot("ForeArm" + s, -r.right, elbow);
            if (Mathf.Abs(foreTilt) > 0.01f)
            {
                Vector3 d2 = (r.bone["Hand" + s].position - r.bone["ForeArm" + s].position).normalized;
                r.Rot("ForeArm" + s, Vector3.Cross(d2, Vector3.down), foreTilt);
            }
            if (side == 0 && Mathf.Abs(wristL) > 0.01f) r.Rot("Hand" + s, -r.right, wristL);
            Fingers(r, s, sgn, c, c, c, c);
        }
    }

    /// <summary>Curl scale per finger: 0 = straight, 1 = fully closed around the katana grip.</summary>
static void Fingers(Rig r, string s, float sgn, float cIndex, float cMiddle, float cRing, float cThumb)
    {
        Vector3 curlAxis = sgn * r.forward;
        string[] names = { "IndexFinger", "MiddleFinger", "RingFinger" };
        float[] cs = { cIndex, cMiddle, cRing };
        for (int i = 0; i < 3; i++)
        {
            r.Hinge(names[i] + "1" + s, curlAxis, 72f * cs[i]);
            r.Hinge(names[i] + "2" + s, curlAxis, 88f * cs[i]);
            r.Hinge(names[i] + "3" + s, curlAxis, 62f * cs[i]);
        }
        // the thumb bones are oriented differently from the fingers, so fold them about their own axis toward the palm
        Vector3 thumbAxis = r.ThumbAxis(s);
        r.HingeAny("Thumb1" + s, thumbAxis, 32f * cThumb);
        r.HingeAny("Thumb2" + s, thumbAxis, 42f * cThumb);
        r.HingeAny("Thumb3" + s, thumbAxis, 42f * cThumb);
    }

    /// <summary>Katana slash with the Hand_L arm: wind up behind, cut forward and down, recover.</summary>
static void PoseAttack(Rig r, float u)
    {
        // overhead chop: raise the katana in front, then cut down and forward, then recover
        float wind = S(0f, 0.30f, u);
        float slash = S(0.40f, 0.58f, u);
        float recover = S(0.68f, 1f, u);

        float swing = Mathf.Lerp(0f, 150f, wind);
        swing = Mathf.Lerp(swing, 45f, slash);
        swing = Mathf.Lerp(swing, 0f, recover);

        float elbow = Mathf.Lerp(40f, 60f, wind);
        elbow = Mathf.Lerp(elbow, 14f, slash);
        elbow = Mathf.Lerp(elbow, 40f, recover);

        float yaw = Mathf.Lerp(0f, 28f, wind);
        yaw = Mathf.Lerp(yaw, -34f, slash);
        yaw = Mathf.Lerp(yaw, 0f, recover);

        float lunge = slash * (1f - recover);
        float lean = 18f * lunge - 8f * wind * (1f - slash);

        r.Rot("Hips", r.up, yaw * 0.35f);
        for (int side = 0; side < 2; side++)
        {
            string sfx = side == 0 ? "_L" : "_R";
            float thigh = side == 0 ? 18f * lunge : -26f * lunge;   // step into the cut
            float knee = 34f * lunge;
            r.Rot("Thigh" + sfx, r.right, thigh);
            r.Rot("Leg" + sfx, r.right, knee);
            r.Rot("Foot" + sfx, r.right, -(thigh + knee) * 0.9f);
        }
        r.Rot("Spine", r.up, yaw * 0.3f);
        r.Rot("Chest", r.up, yaw * 0.45f);
        r.Rot("Chest", r.right, lean);
        r.Rot("Head", r.up, -yaw * 0.5f);
        r.Rot("Tail", r.right, 6f * lunge);
        for (int i = 0; i < TailBones.Length; i++)
            r.Rot(TailBones[i], r.up, -yaw * 0.25f);

        // keep the blade pitched the way we want while the arm moves: up at the top of the swing, down at the end of the cut
        float target = Mathf.Lerp(28f, 100f, wind);
        target = Mathf.Lerp(target, -25f, slash);
        target = Mathf.Lerp(target, 28f, recover);
        float wrist = target - 28f - (swing + elbow - 40f) + lean;

        ArmsW(r, swing, elbow, -swing * 0.2f + 4f, 30f, true, 78f, wrist);
    }

    /// <summary>Hit from behind: arch back, arms fly up, knees buckle, topple forward onto the floor.</summary>
static void PoseDefeat(Rig r, float u)
    {
        float hit = S(0f, 0.14f, u) * (1f - S(0.18f, 0.42f, u));
        float fall = S(0.16f, 0.78f, u);
        float theta = 90f * Mathf.Pow(fall, 1.4f);
        float buckle = S(0.08f, 0.4f, u);
        float prone = S(0.5f, 0.92f, u);

        r.Rot("Hips", r.right, theta - 16f * hit);
        for (int side = 0; side < 2; side++)
        {
            string sfx = side == 0 ? "_L" : "_R";
            r.Rot("Thigh" + sfx, r.right, 18f * buckle * (1f - fall));
            r.Rot("Leg" + sfx, r.right, 50f * buckle * (1f - fall * 0.6f));
        }
        r.Rot("Spine", r.right, -10f * hit);
        r.Rot("Chest", r.right, -18f * hit);
        r.Rot("Neck", r.right, -14f * hit + dfNeck * fall);
        r.Rot("Head", r.right, -10f * fall);
        r.Rot("Tail", r.right, -theta * 0.92f);
        for (int i = 0; i < TailBones.Length; i++)
            r.Rot(TailBones[i], r.up, 10f * Mathf.Sin(u * 9f - 0.5f * i) * (1f - fall));

        // arms fly up when hit, then sprawl forward along the floor (angles solved against the body mesh)
        float flail = 1f - prone;
        float armUp = -85f * hit * flail;
        float lowerParam = Mathf.Lerp(Mathf.Lerp(78f, 40f, hit), 34f, prone);
        ArmsW(r, armUp, (16f + 30f * hit) * flail, armUp, (16f + 30f * hit) * flail, false, lowerParam, 0f, 0.35f,
              dfYaw * prone, dfTilt * prone, dfFore * prone);

        var hips = r.bone["Hips"];
        Vector3 p = r.hipsBaseWorld;
        p += r.forward * (0.55f * fall) + r.forward * (-0.12f * hit);
        p.y = Mathf.Lerp(r.hipsBaseWorld.y, 0.2f, fall);
        hips.position = p;
    }

static float Key(float u, float[] times, float[] vals)
    {
        for (int i = 1; i < times.Length; i++)
            if (u <= times[i]) return Mathf.Lerp(vals[i - 1], vals[i], S(times[i - 1], times[i], u));
        return vals[vals.Length - 1];
    }

    /// <summary>Spotted! Flinch, shiver, and whip the head left and right looking for the danger.</summary>
    static void PoseScared(Rig r, float u)
    {
        float c = S(0f, 0.1f, u);
        float[] tt = { 0f, 0.14f, 0.32f, 0.44f, 0.6f, 0.72f, 0.88f, 1f };
        float[] yaw = { 0f, 0f, 55f, 55f, -55f, -55f, 18f, 0f };
        float look = Key(u, tt, yaw);
        float tremble = Mathf.Sin(u * 70f);

        for (int side = 0; side < 2; side++)
        {
            string sfx = side == 0 ? "_L" : "_R";
            float thigh = -20f * c;
            float knee = 40f * c;
            r.Rot("Thigh" + sfx, r.right, thigh);
            r.Rot("Leg" + sfx, r.right, knee);
            r.Rot("Foot" + sfx, r.right, -(thigh + knee) * 0.9f);
        }
        r.Rot("Hips", r.up, 2f * tremble * c);
        r.Rot("Chest", r.right, -10f * c);
        r.Rot("Chest", r.forward, 2.5f * tremble * c);
        r.Rot("Chest", r.up, look * 0.2f);
        r.Rot("Neck", r.right, 12f * c);
        r.Rot("Neck", r.up, look * 0.35f);
        r.Rot("Head", r.up, look * 0.55f);
        r.Rot("Head", r.forward, 4f * Mathf.Sin(u * 50f) * c);
        r.Rot("Tail", r.right, -15f * c);
        for (int i = 0; i < TailBones.Length; i++)
            r.Rot(TailBones[i], r.up, 6f * Mathf.Sin(u * 45f - 0.6f * i) * c);

        // hands pulled up in front of the chest, katana held up defensively, free hand open and shaking
        float swingL = Mathf.Lerp(0f, 35f, c);
        float elbowL = Mathf.Lerp(40f, 85f, c);
        float swingR = Mathf.Lerp(0f, 40f, c) + 3f * tremble * c;
        float elbowR = Mathf.Lerp(16f, 100f, c);
        float pitch = Mathf.Lerp(28f, 75f, c);
        float wrist = pitch - 28f - (swingL + elbowL - 40f) - 10f * c;
        ArmsW(r, swingL, elbowL, swingR, elbowR, true, 78f, wrist, 0.15f);
    }

    /// <summary>Ninja hand seal: both hands in front of the chest, index and middle fingers pointing up.</summary>
    static void PoseNinjutsu(Rig r, float ph)
    {
        float sway = Mathf.Sin(ph);
        for (int side = 0; side < 2; side++)
        {
            string sfx = side == 0 ? "_L" : "_R";
            float thigh = -20f;
            float knee = 38f;
            r.Rot("Thigh" + sfx, r.right, thigh);
            r.Rot("Leg" + sfx, r.right, knee);
            r.Rot("Foot" + sfx, r.right, -(thigh + knee) * 0.9f);
        }
        r.Rot("Hips", r.up, 2f * sway);
        r.Rot("Chest", r.right, 8f + 1.5f * sway);
        r.Rot("Head", r.right, -6f);
        r.Rot("Tail", r.right, 8f);
        for (int i = 0; i < TailBones.Length; i++)
            r.Rot(TailBones[i], r.up, 3f * Mathf.Sin(ph - 0.5f * i));
        SealArms(r, sealLower, sealSwing, sealElbow, sealForeUp, sealYaw, sealWrist, sealUpperYaw);   // angles searched against the body mesh (SolveSeal)
    }

static void SealArms(Rig r, float lower, float swing, float elbow, float foreUp, float yawIn, float wrist, float upperYaw)
    {
        for (int side = 0; side < 2; side++)
        {
            string s = side == 0 ? "_L" : "_R";
            float sgn = side == 0 ? -1f : 1f;
            r.Rot("Arm" + s, r.forward, sgn * lower);
            r.Rot("Arm" + s, -r.right, swing);
            r.Rot("Arm" + s, r.up, sgn * upperYaw);          // angle the whole arm in toward the middle
            r.Rot("ForeArm" + s, -r.right, elbow);
            r.Rot("ForeArm" + s, r.forward, -sgn * foreUp);   // raise the forearm up beside the head
            r.Rot("ForeArm" + s, r.up, sgn * yawIn);          // bring the forearms together at the middle
            Vector3 d = (r.bone["Hand" + s].position - r.bone["ForeArm" + s].position).normalized;
            r.Rot("Hand" + s, Vector3.Cross(d, Vector3.up), wrist);   // fingers point up
            Fingers(r, s, sgn, 0f, 0f, 1f, 1f);
        }
    }

    /// <summary>Skins a thin sample of the forearm/hand vertices and of the head/torso vertices to measure how close the hands come to the body.</summary>
    class SealProbe
    {
        class Sel { public Vector3[] v; public BoneWeight[] w; public Matrix4x4[] bind; public Transform[] bones; public List<int> limb = new List<int>(); public List<int> core = new List<int>(); }
        readonly List<Sel> sels = new List<Sel>();

        public SealProbe(Transform model)
        {
            int nl = 0, nc = 0;
            foreach (var smr in model.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                var mesh = smr.sharedMesh;
                if (mesh == null) continue;
                var sel = new Sel { v = mesh.vertices, w = mesh.boneWeights, bind = mesh.bindposes, bones = smr.bones };
                for (int i = 0; i < sel.v.Length; i++)
                {
                    var b = sel.bones[sel.w[i].boneIndex0];
                    string n = b != null ? b.name : "";
                    bool limb = n.Contains("ForeArm") || n.Contains("Hand") || n.Contains("Finger") || n.Contains("Thumb");
                    bool core = !limb && (n.Contains("Head") || n.Contains("Jaw") || n.Contains("Neck") || n.Contains("Chest") || n.Contains("Spine") || n.Contains("Hips"));
                    if (limb && (nl++ % 10) == 0) sel.limb.Add(i);
                    else if (core && (nc++ % 12) == 0) sel.core.Add(i);
                }
                sels.Add(sel);
            }
        }

        static Vector3 Skin(Sel s, Matrix4x4[] bm, int i)
        {
            var w = s.w[i];
            Vector3 p = bm[w.boneIndex0].MultiplyPoint3x4(s.v[i]) * w.weight0;
            if (w.weight1 > 0f) p += bm[w.boneIndex1].MultiplyPoint3x4(s.v[i]) * w.weight1;
            if (w.weight2 > 0f) p += bm[w.boneIndex2].MultiplyPoint3x4(s.v[i]) * w.weight2;
            if (w.weight3 > 0f) p += bm[w.boneIndex3].MultiplyPoint3x4(s.v[i]) * w.weight3;
            return p;
        }

        /// <summary>Smallest distance (m) between a forearm/hand vertex and a head/torso vertex.</summary>
        public float MinDist()
        {
            var limb = new List<Vector3>(); var core = new List<Vector3>();
            foreach (var s in sels)
            {
                var bm = new Matrix4x4[s.bones.Length];
                for (int i = 0; i < bm.Length; i++) bm[i] = s.bones[i] != null ? s.bones[i].localToWorldMatrix * s.bind[i] : Matrix4x4.identity;
                foreach (int i in s.limb) limb.Add(Skin(s, bm, i));
                foreach (int i in s.core) core.Add(Skin(s, bm, i));
            }
            float best = float.MaxValue;
            foreach (var a in limb) foreach (var b in core) best = Mathf.Min(best, (a - b).sqrMagnitude);
            return Mathf.Sqrt(best);
        }
    }

    /// <summary>Random search + hill climb for the Ninja-Peach seal: elbows well out from the body, forearms up, hands meeting in front of the face.</summary>
    static void SolveSeal(Transform model, float wantOut, float wantY, float wantFwd)
    {
        var rig = new Rig(model);
        var probe = new SealProbe(model);
        var rnd = new System.Random(11);
        System.Func<double, double, float> rr = (a, b) => (float)(a + (b - a) * rnd.NextDouble());
        float[] lo = { 0f, 50f, -10f, -10f, 0f, -30f, 0f };
        float[] hi = { 45f, 90f, 50f, 50f, 100f, 90f, 70f };

        System.Func<float[], string, float> eval = (p, log) =>
        {
            sealLower = p[0]; sealSwing = p[1]; sealElbow = p[2]; sealForeUp = p[3]; sealYaw = p[4]; sealWrist = p[5]; sealUpperYaw = p[6];
            rig.Restore();
            PoseNinjutsu(rig, 0f);
            Vector3 chest = rig.bone["Chest"].position;
            Vector3 tipL = rig.bone["MiddleFinger3_L"].position, tipR = rig.bone["MiddleFinger3_R"].position;
            Vector3 hL = rig.bone["Hand_L"].position, hR = rig.bone["Hand_R"].position;
            Vector3 eL = rig.bone["ForeArm_L"].position, eR = rig.bone["ForeArm_R"].position;
            float dTip = (tipL - tipR).magnitude;
            Vector3 mid = (hL + hR) * 0.5f;
            float outAvg = (Mathf.Abs(Vector3.Dot(eL - chest, rig.right)) + Mathf.Abs(Vector3.Dot(eR - chest, rig.right))) * 0.5f;
            float fwd = Vector3.Dot(mid - chest, rig.forward);
            float up = ((tipL.y - hL.y) + (tipR.y - hR.y)) * 0.5f;
            float clear = probe.MinDist();
            float rise = ((eL.y - rig.bone["Arm_L"].position.y) + (eR.y - rig.bone["Arm_R"].position.y)) * 0.5f;   // elbow height above the shoulder joint
            float cost = 3f * Mathf.Max(0f, -0.04f - rise) + 8f * Mathf.Max(0f, dTip - 0.04f) + 3f * Mathf.Abs(mid.y - wantY) + 4f * Mathf.Max(0f, wantOut - outAvg)
                       + 30f * Mathf.Max(0f, 0.15f - clear) + 8f * Mathf.Max(0f, 0.07f - up) + 10f * Mathf.Max(0f, wantFwd - fwd);
            if (log != null)
                Debug.Log(log + " lower=" + p[0].ToString("F0") + " swing=" + p[1].ToString("F0") + " elbow=" + p[2].ToString("F0") + " foreUp=" + p[3].ToString("F0") + " yaw=" + p[4].ToString("F0") + " wrist=" + p[5].ToString("F0") + " upperYaw=" + p[6].ToString("F0")
                          + " | tipGap=" + dTip.ToString("F3") + " elbowOut=" + outAvg.ToString("F3") + " handY=" + (mid.y - rig.hipsBaseWorld.y).ToString("F3") + " (chestY " + (chest.y - rig.hipsBaseWorld.y).ToString("F3") + ") fwd=" + fwd.ToString("F3") + " elbowRise=" + rise.ToString("F3") + " fingersUp=" + up.ToString("F3") + " clearance=" + clear.ToString("F3") + " cost=" + cost.ToString("F3"));
            return cost;
        };

        eval(new float[] { sealLower, sealSwing, sealElbow, sealForeUp, sealYaw, sealWrist, sealUpperYaw }, "Seal BEFORE (hand y is relative to hips)");

        float best = float.MaxValue; var bp = new float[7];
        for (int it = 0; it < 2500; it++)
        {
            var p = new float[7];
            for (int k = 0; k < 7; k++) p[k] = rr(lo[k], hi[k]);
            float c = eval(p, null);
            if (c < best) { best = c; bp = p; }
        }
        for (int it = 0; it < 1500; it++)
        {
            float step = Mathf.Lerp(14f, 1.5f, it / 1500f);
            var p = (float[])bp.Clone();
            for (int k = 0; k < 7; k++) p[k] = Mathf.Clamp(p[k] + rr(-step, step), lo[k], hi[k]);
            float c = eval(p, null);
            if (c < best) { best = c; bp = p; }
        }
        eval(bp, "Seal AFTER");
    }


    // ================================== katana grip ==================================

    static void ComputeKatanaOffset(Transform model, out Vector3 posOffset, out Quaternion rotOffset)
    {
        var rig = new Rig(model);
        Pose(rig, Kind.Idle, 0f, 0f, 0f, true);
        rig.Ground(0f);
        var hand = rig.bone["Hand_L"];
        var mid = FindDeep(model, "MiddleFinger1_L");
        Vector3 palm = hand.position + (mid.position - hand.position) * 0.6f;

        // blade points forward and a little up, like a ready stance with the wrist cocked
        Vector3 blade = Quaternion.AngleAxis(-28f, rig.right) * rig.forward;
        // the katana mesh runs along the pivot's Z axis: tip toward -Z (0.34 m), handle toward +Z (tsuba 0.88 m, pommel 1.36 m)
        Quaternion world = Quaternion.LookRotation(-blade, Vector3.up);
        Vector3 pivot = palm + blade * 1.1f;   // palm sits on the middle of the handle

        posOffset = hand.InverseTransformPoint(pivot);
        rotOffset = Quaternion.Inverse(hand.rotation) * world;
        rig.Restore();
    }

    static void ApplyKatanaOffset(Vector3 pos, Quaternion rot)
    {
        var contents = PrefabUtility.LoadPrefabContents(PlayerPrefabPath);
        try
        {
            Transform hand = FindDeep(contents.transform, "Hand_L");
            int n = 0;
            foreach (var f in contents.GetComponentsInChildren<BoneFollower>(true))
            {
                f.bone = hand;
                f.useOffsets = true;
                f.positionOffset = pos;
                f.rotationOffset = rot;
                n++;
            }
            var attack = contents.GetComponent<RexAttack>();
            if (attack != null) attack.animator = contents.GetComponentInChildren<Animator>(true);
            PrefabUtility.SaveAsPrefabAsset(contents, PlayerPrefabPath);
            Debug.Log("Katana grip stored on " + n + " BoneFollower(s) in Player.prefab.");
        }
        finally
        {
            PrefabUtility.UnloadPrefabContents(contents);
        }
    }

    // ================================== baking =======================================

    static AnimationClip Bake(Transform model, string assetPath, Kind kind, float length, float A, float K,
                              bool loop, int frames, bool grip)
    {
        var rig = new Rig(model);

        var rots = new Dictionary<string, Quaternion[]>();
        foreach (var n in rig.bone.Keys) rots[n] = new Quaternion[frames + 1];
        var hipsPos = new Vector3[frames + 1];
        Probe probe = kind == Kind.Defeat ? new Probe(model) : null;

        for (int i = 0; i <= frames; i++)
        {
            rig.Restore();
            float t;
            float breathe = 0f;
            if (loop)
            {
                int fi = i == frames ? 0 : i; // last key repeats the first so the loop is seamless
                t = fi * 2f * Mathf.PI / frames;
                if (kind == Kind.Idle) breathe = 0.012f * Mathf.Sin(t);
            }
            else
            {
                t = i / (float)frames;
            }
            Pose(rig, kind, t, A, K, grip);
            if (kind == Kind.Defeat) GroundMesh(rig, probe, 0.005f);   // nothing may sink below the floor
            else rig.Ground(breathe);

            foreach (var kv in rig.bone) rots[kv.Key][i] = kv.Value.localRotation;
            hipsPos[i] = rig.bone["Hips"].localPosition;
        }
        rig.Restore();

        var clip = AssetDatabase.LoadAssetAtPath<AnimationClip>(assetPath);
        if (clip != null)
        {
            foreach (var b in AnimationUtility.GetCurveBindings(clip)) AnimationUtility.SetEditorCurve(clip, b, null);
        }
        else
        {
            clip = new AnimationClip { frameRate = 30f, name = System.IO.Path.GetFileNameWithoutExtension(assetPath) };
            AssetDatabase.CreateAsset(clip, assetPath);
        }

        foreach (var kv in rig.bone)
        {
            string path = AnimationUtility.CalculateTransformPath(kv.Value, model);
            var q = rots[kv.Key];
            SetCurves(clip, path, "m_LocalRotation", length, frames, i => q[i].x, i => q[i].y, i => q[i].z, i => q[i].w);
            if (kv.Key == "Hips")
                SetCurves(clip, path, "m_LocalPosition", length, frames, i => hipsPos[i].x, i => hipsPos[i].y, i => hipsPos[i].z, null);
        }

        clip.EnsureQuaternionContinuity();
        var settings = AnimationUtility.GetAnimationClipSettings(clip);
        settings.loopTime = loop;
        AnimationUtility.SetAnimationClipSettings(clip, settings);
        EditorUtility.SetDirty(clip);
        return clip;
    }

    static void SetCurves(AnimationClip clip, string path, string prop, float length, int frames,
                          System.Func<int, float> fx, System.Func<int, float> fy, System.Func<int, float> fz, System.Func<int, float> fw)
    {
        var comps = new List<KeyValuePair<string, System.Func<int, float>>>
        {
            new KeyValuePair<string, System.Func<int, float>>(".x", fx),
            new KeyValuePair<string, System.Func<int, float>>(".y", fy),
            new KeyValuePair<string, System.Func<int, float>>(".z", fz),
        };
        if (fw != null) comps.Add(new KeyValuePair<string, System.Func<int, float>>(".w", fw));

        foreach (var c in comps)
        {
            var curve = new AnimationCurve();
            for (int i = 0; i <= frames; i++)
                curve.AddKey(new Keyframe(length * i / frames, c.Value(i)));
            for (int i = 0; i <= frames; i++) curve.SmoothTangents(i, 0f);
            AnimationUtility.SetEditorCurve(clip, EditorCurveBinding.FloatCurve(path, typeof(Transform), prop + c.Key), curve);
        }
    }

    // ================================ controllers ====================================

    static AvatarMask BuildUpperBodyMask(Transform model)
    {
        var mask = AssetDatabase.LoadAssetAtPath<AvatarMask>(UpperBodyMaskPath);
        if (mask == null)
        {
            mask = new AvatarMask();
            AssetDatabase.CreateAsset(mask, UpperBodyMaskPath);
        }

        var all = model.GetComponentsInChildren<Transform>(true);
        Transform spine = FindDeep(model, "Spine");
        Transform shL = FindDeep(model, "Shoulder_L");
        Transform shR = FindDeep(model, "Shoulder_R");

        mask.transformCount = all.Length;
        for (int i = 0; i < all.Length; i++)
        {
            string path = all[i] == model ? "" : AnimationUtility.CalculateTransformPath(all[i], model);
            mask.SetTransformPath(i, path);
            bool active = all[i] != model && (IsUnder(all[i], spine, model) || IsUnder(all[i], shL, model) || IsUnder(all[i], shR, model));
            mask.SetTransformActive(i, active);
        }
        EditorUtility.SetDirty(mask);
        return mask;
    }

    static bool IsUnder(Transform t, Transform ancestor, Transform stop)
    {
        if (ancestor == null) return false;
        while (t != null && t != stop)
        {
            if (t == ancestor) return true;
            t = t.parent;
        }
        return false;
    }

    static AnimatorController SetupRexController(AnimationClip idle, AnimationClip walk, AnimationClip sneak,
                                                 AnimationClip attack, AnimationClip scared, AnimationClip seal, AvatarMask upperBody,
                                                 AnimationClip blink, AvatarMask eyeMask)
    {
        var ctrl = AssetDatabase.LoadAssetAtPath<AnimatorController>(RexControllerPath)
                   ?? AnimatorController.CreateAnimatorControllerAtPath(RexControllerPath);
        EnsureParam(ctrl, "Speed", AnimatorControllerParameterType.Float);
        EnsureParam(ctrl, "Sneaking", AnimatorControllerParameterType.Bool);
        EnsureParam(ctrl, "Attack", AnimatorControllerParameterType.Trigger);

        var sm = ctrl.layers[0].stateMachine;
        var sIdle = GetOrAddState(sm, "Idle");
        var sWalk = GetOrAddState(sm, "Walk");
        var sSneak = GetOrAddState(sm, "Sneak");
        sIdle.motion = idle; sWalk.motion = walk; sSneak.motion = sneak;
        sm.defaultState = sIdle;
        ClearTransitions(sm);

        Link(sIdle, sWalk, Cond.Greater("Speed", 0.1f), Cond.Off("Sneaking"));
        Link(sIdle, sSneak, Cond.Greater("Speed", 0.1f), Cond.On("Sneaking"));
        Link(sWalk, sIdle, Cond.Less("Speed", 0.1f));
        Link(sWalk, sSneak, Cond.On("Sneaking"));
        Link(sSneak, sIdle, Cond.Less("Speed", 0.1f));
        Link(sSneak, sWalk, Cond.Off("Sneaking"));

        // spotted: startled look-around, then the ninjutsu hand seal (held until the model is hidden for the log trick)
        EnsureParam(ctrl, "Caught", AnimatorControllerParameterType.Trigger);
        var sScared = GetOrAddState(sm, "Scared");
        var sSeal = GetOrAddState(sm, "Ninjutsu");
        sScared.motion = scared; sSeal.motion = seal;
        var anyScared = sm.AddAnyStateTransition(sScared);
        anyScared.hasExitTime = false;
        anyScared.hasFixedDuration = true;
        anyScared.duration = 0.08f;
        anyScared.canTransitionToSelf = false;
        anyScared.AddCondition(AnimatorConditionMode.If, 0f, "Caught");
        var toSeal = sScared.AddTransition(sSeal);
        toSeal.hasExitTime = true;
        toSeal.exitTime = 0.97f;
        toSeal.hasFixedDuration = true;
        toSeal.duration = 0.1f;

        // upper-body layer for the katana swing: legs keep walking underneath
        for (int i = ctrl.layers.Length - 1; i >= 1; i--) ctrl.RemoveLayer(i);
        ctrl.AddLayer("Attack");
        var layers = ctrl.layers;
        layers[1].defaultWeight = 1f;
        layers[1].blendingMode = AnimatorLayerBlendingMode.Override;
        layers[1].avatarMask = upperBody;
        ctrl.layers = layers;

        var asm = ctrl.layers[1].stateMachine;
        var empty = asm.AddState("Empty");
        var swing = asm.AddState("Attack");
        swing.motion = attack;
        asm.defaultState = empty;

        var go = empty.AddTransition(swing);
        go.hasExitTime = false;
        go.hasFixedDuration = true;
        go.duration = 0.04f;
        go.AddCondition(AnimatorConditionMode.If, 0f, "Attack");

        var back = swing.AddTransition(empty);
        back.hasExitTime = true;
        back.exitTime = 0.9f;
        back.hasFixedDuration = true;
        back.duration = 0.1f;

        AddBlinkLayer(ctrl, blink, eyeMask);

        EditorUtility.SetDirty(ctrl);
        return ctrl;
    }

    static AnimatorController SetupDinoController(AnimationClip idle, AnimationClip walk, AnimationClip defeat, AnimationClip blink, AvatarMask eyeMask)
    {
        var ctrl = AssetDatabase.LoadAssetAtPath<AnimatorController>(DinoControllerPath)
                   ?? AnimatorController.CreateAnimatorControllerAtPath(DinoControllerPath);
        EnsureParam(ctrl, "Speed", AnimatorControllerParameterType.Float);
        EnsureParam(ctrl, "Defeated", AnimatorControllerParameterType.Trigger);

        var sm = ctrl.layers[0].stateMachine;
        var sIdle = GetOrAddState(sm, "Idle");
        var sWalk = GetOrAddState(sm, "Walk");
        var sDefeat = GetOrAddState(sm, "Defeated");
        sIdle.motion = idle; sWalk.motion = walk; sDefeat.motion = defeat;
        sm.defaultState = sIdle;
        ClearTransitions(sm);

        Link(sIdle, sWalk, Cond.Greater("Speed", 0.1f));
        Link(sWalk, sIdle, Cond.Less("Speed", 0.1f));

        var any = sm.AddAnyStateTransition(sDefeat);
        any.hasExitTime = false;
        any.hasFixedDuration = true;
        any.duration = 0.08f;
        any.canTransitionToSelf = false;
        any.AddCondition(AnimatorConditionMode.If, 0f, "Defeated");

        AddBlinkLayer(ctrl, blink, eyeMask);

        EditorUtility.SetDirty(ctrl);
        return ctrl;
    }

    struct Cond
    {
        public string param; public AnimatorConditionMode mode; public float value;
        public static Cond Greater(string p, float v) { return new Cond { param = p, mode = AnimatorConditionMode.Greater, value = v }; }
        public static Cond Less(string p, float v) { return new Cond { param = p, mode = AnimatorConditionMode.Less, value = v }; }
        public static Cond On(string p) { return new Cond { param = p, mode = AnimatorConditionMode.If, value = 0f }; }
        public static Cond Off(string p) { return new Cond { param = p, mode = AnimatorConditionMode.IfNot, value = 0f }; }
    }

    static void Link(AnimatorState from, AnimatorState to, params Cond[] conds)
    {
        var t = from.AddTransition(to);
        t.hasExitTime = false;
        t.hasFixedDuration = true;
        t.duration = 0.15f;
        foreach (var c in conds) t.AddCondition(c.mode, c.value, c.param);
    }

    static void ClearTransitions(AnimatorStateMachine sm)
    {
        foreach (var s in sm.states)
            foreach (var t in s.state.transitions) s.state.RemoveTransition(t);
        foreach (var t in sm.anyStateTransitions) sm.RemoveAnyStateTransition(t);
    }

    static AnimatorState GetOrAddState(AnimatorStateMachine sm, string name)
    {
        foreach (var s in sm.states) if (s.state.name == name) return s.state;
        return sm.AddState(name);
    }

    static void EnsureParam(AnimatorController ctrl, string name, AnimatorControllerParameterType type)
    {
        foreach (var p in ctrl.parameters) if (p.name == name) return;
        ctrl.AddParameter(name, type);
    }

    // ================================== helpers ======================================

    static Transform FindDeep(Transform root, string name)
    {
        foreach (var t in root.GetComponentsInChildren<Transform>(true))
            if (t.name == name) return t;
        return null;
    }

    static void EnsureFolder(string path)
    {
        if (AssetDatabase.IsValidFolder(path)) return;
        string parent = System.IO.Path.GetDirectoryName(path).Replace('\\', '/');
        EnsureFolder(parent);
        AssetDatabase.CreateFolder(parent, System.IO.Path.GetFileName(path));
    }
}
