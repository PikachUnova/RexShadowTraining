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

    enum Kind { Idle, Walk, Sneak, Attack, Defeat }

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
            var mask = BuildUpperBodyMask(rexModel);
            SetupRexController(rexIdle, rexWalk, rexSneak, rexAttack, mask);
            ComputeKatanaOffset(rexModel, out katanaPos, out katanaRot);

            // ----- guards -----
            var dinoIdle = Bake(dinoModel, DinoFolder + "/Dino_Idle.anim", Kind.Idle, 2.6f, 0f, 0f, true, 24, false);
            var dinoWalk = Bake(dinoModel, DinoFolder + "/Dino_Walk.anim", Kind.Walk, 0.9f, 26f, 36f, true, 24, false);
            var dinoDefeat = Bake(dinoModel, DinoFolder + "/Dino_Defeat.anim", Kind.Defeat, 1.2f, 0f, 0f, false, 36, false);
            SetupDinoController(dinoIdle, dinoWalk, dinoDefeat);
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
            }
            foreach (var n in FootPoints)
            {
                var t = FindDeep(model, n);
                if (t != null) feet.Add(t);
            }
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
    static void ArmsW(Rig r, float swingL, float elbowL, float swingR, float elbowR, bool grip, float lower, float wristL)
    {
        for (int side = 0; side < 2; side++)
        {
            string s = side == 0 ? "_L" : "_R";
            float sgn = side == 0 ? -1f : 1f;       // lowering/curling direction about the forward axis
            float swing = side == 0 ? swingL : swingR;
            float elbow = side == 0 ? elbowL : elbowR;
            float c = (grip && side == 0) ? 1f : 0.55f;

            r.Rot("Arm" + s, r.forward, sgn * lower);
            r.Rot("Arm" + s, -r.right, swing);
            r.Rot("ForeArm" + s, -r.right, elbow);
            if (side == 0 && Mathf.Abs(wristL) > 0.01f) r.Rot("Hand" + s, -r.right, wristL);

            Vector3 curlAxis = sgn * r.forward;
            string[] fingers = { "IndexFinger", "MiddleFinger", "RingFinger" };
            foreach (var f in fingers)
            {
                r.Hinge(f + "1" + s, curlAxis, 72f * c);
                r.Hinge(f + "2" + s, curlAxis, 88f * c);
                r.Hinge(f + "3" + s, curlAxis, 62f * c);
            }
            r.Hinge("Thumb1" + s, curlAxis, 18f * c);
            r.Hinge("Thumb2" + s, curlAxis, 30f * c);
            r.Hinge("Thumb3" + s, curlAxis, 30f * c);
        }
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

        r.Rot("Hips", r.right, theta - 16f * hit);
        for (int side = 0; side < 2; side++)
        {
            string sfx = side == 0 ? "_L" : "_R";
            r.Rot("Thigh" + sfx, r.right, 18f * buckle * (1f - fall));
            r.Rot("Leg" + sfx, r.right, 50f * buckle * (1f - fall * 0.6f));
        }
        r.Rot("Spine", r.right, -10f * hit);
        r.Rot("Chest", r.right, -18f * hit);
        r.Rot("Neck", r.right, -14f * hit - 20f * fall);
        r.Rot("Head", r.right, -10f * fall);
        r.Rot("Tail", r.right, -theta * 0.92f);
        for (int i = 0; i < TailBones.Length; i++)
            r.Rot(TailBones[i], r.up, 10f * Mathf.Sin(u * 9f - 0.5f * i) * (1f - fall));

        float armUp = -85f * hit;
        Arms(r, armUp, 16f + 30f * hit, armUp, 16f + 30f * hit, false, Mathf.Lerp(78f, 40f, hit));

        var hips = r.bone["Hips"];
        Vector3 p = r.hipsBaseWorld;
        p += r.forward * (0.55f * fall) + r.forward * (-0.12f * hit);
        p.y = Mathf.Lerp(r.hipsBaseWorld.y, 0.2f, fall);
        hips.position = p;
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
            if (kind != Kind.Defeat) rig.Ground(breathe);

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
                                                 AnimationClip attack, AvatarMask upperBody)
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

        EditorUtility.SetDirty(ctrl);
        return ctrl;
    }

    static AnimatorController SetupDinoController(AnimationClip idle, AnimationClip walk, AnimationClip defeat)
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
