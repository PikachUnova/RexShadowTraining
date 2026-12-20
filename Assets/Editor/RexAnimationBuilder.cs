using System.Collections.Generic;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;

/// <summary>
/// Bakes simple Idle / Walk / Sneak animation clips for Rex and Idle / Walk for the guards.
/// The models ship without animation, so each clip is built by posing the real skeleton
/// (forward kinematics) once per frame, keeping the lowest foot on the floor, and recording the bones.
/// Menu: Tools > Zen Castle > Build Animations (also called at the end of Build Level).
/// </summary>
public static class RexAnimationBuilder
{
    const string RexFolder = "Assets/Character/Animations";
    const string DinoFolder = "Assets/Enemies/Animations";
    const string RexControllerPath = "Assets/Character/RexAnimator.controller";
    const string DinoControllerPath = "Assets/Enemies/DinoAnimator.controller";
    const int Frames = 24;

    enum Kind { Idle, Walk, Sneak }

    // parents first, so rotations stack like a real skeleton
    static readonly string[] KeyedBones =
    {
        "Hips", "Spine", "Chest", "Neck", "Head",
        "Shoulder_L", "Arm_L", "ForeArm_L", "Hand_L",
        "Shoulder_R", "Arm_R", "ForeArm_R", "Hand_R",
        "Thigh_L", "Leg_L", "Foot_L", "Thigh_R", "Leg_R", "Foot_R",
        "Tail", "Tail1", "Tail2", "Tail3", "Tail4", "Tail5", "Tail6", "Tail7"
    };
    static readonly string[] TailBones = { "Tail", "Tail1", "Tail2", "Tail3", "Tail4", "Tail5", "Tail6", "Tail7" };
    static readonly string[] FootPoints = { "Heel_L", "Heel_R", "MiddleToe3_L", "MiddleToe3_R" };

    [MenuItem("Tools/Zen Castle/Build Animations")]
    public static void BakeAndAssign()
    {
        var rexRoot = GameObject.Find("/Player") ?? GameObject.Find("/Rex");
        if (rexRoot == null) { Debug.LogError("Build Animations: no Player (or Rex) object in the scene."); return; }
        Transform rexModel = rexRoot.transform.Find("RexPlayer");
        if (rexModel == null) { Debug.LogError("Build Animations: no RexPlayer child under " + rexRoot.name); return; }

        var guards = Object.FindObjectsByType<Patroller>(FindObjectsSortMode.None);
        Transform guardModel = null;
        foreach (var g in guards) if (g.visualRoot != null) { guardModel = g.visualRoot; break; }

        EnsureFolder(RexFolder);
        EnsureFolder(DinoFolder);

        // ----- Rex clips -----
        var rexIdle = Bake(rexModel, RexFolder + "/Rex_Idle.anim", Kind.Idle, 2.4f, 0f, 0f);
        var rexWalk = Bake(rexModel, RexFolder + "/Rex_Walk.anim", Kind.Walk, 0.65f, 30f, 42f);
        var rexSneak = Bake(rexModel, RexFolder + "/Rex_Sneak.anim", Kind.Sneak, 1.0f, 10f, 22f);
        var rexCtrl = SetupRexController(rexIdle, rexWalk, rexSneak);
        AddAnimator(rexModel, rexCtrl);

        // ----- guard clips -----
        if (guardModel != null)
        {
            var dinoIdle = Bake(guardModel, DinoFolder + "/Dino_Idle.anim", Kind.Idle, 2.6f, 0f, 0f);
            var dinoWalk = Bake(guardModel, DinoFolder + "/Dino_Walk.anim", Kind.Walk, 0.9f, 26f, 36f);
            var dinoCtrl = SetupDinoController(dinoIdle, dinoWalk);
            foreach (var g in guards)
            {
                if (g.visualRoot == null) continue;
                g.animator = AddAnimator(g.visualRoot, dinoCtrl);
                EditorUtility.SetDirty(g);
            }
        }

        AssetDatabase.SaveAssets();
        Debug.Log("Animations built: Rex (Idle/Walk/Sneak) and guards (Idle/Walk).");
    }

    // ============================== skeleton rig =====================================

    class Rig
    {
        public readonly Transform model;
        public readonly Dictionary<string, Transform> bone = new Dictionary<string, Transform>();
        readonly List<Transform> feet = new List<Transform>();
        readonly Dictionary<Transform, Vector3> basePos = new Dictionary<Transform, Vector3>();
        readonly Dictionary<Transform, Quaternion> baseRot = new Dictionary<Transform, Quaternion>();
        public readonly Vector3 right, up, forward;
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
                if (t == null) { Debug.LogWarning("Animation bake: bone '" + n + "' not found on " + model.name); continue; }
                bone[n] = t;
                basePos[t] = t.localPosition;
                baseRot[t] = t.localRotation;
            }
            foreach (var n in FootPoints)
            {
                var t = FindDeep(model, n);
                if (t != null) feet.Add(t);
            }
            baseLow = Low();
        }

        public void Restore()
        {
            foreach (var kv in basePos) kv.Key.localPosition = kv.Value;
            foreach (var kv in baseRot) kv.Key.localRotation = kv.Value;
        }

        public void Rot(string name, Vector3 axis, float degrees)
        {
            if (!bone.TryGetValue(name, out var t)) return;
            t.rotation = Quaternion.AngleAxis(degrees, axis) * t.rotation;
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
            if (!bone.TryGetValue("Hips", out var hips)) return;
            hips.position += Vector3.up * ((baseLow - Low()) + extraUp);
        }
    }

    // ================================== poses ========================================

    static void Pose(Rig r, Kind kind, float ph, float A, float K)
    {
        switch (kind)
        {
            case Kind.Idle:
                r.Rot("Chest", r.right, 1.4f * Mathf.Sin(ph));
                r.Rot("Head", r.right, -1.8f * Mathf.Sin(ph + 0.7f));
                r.Rot("Hips", r.forward, 0.8f * Mathf.Sin(ph));
                for (int i = 0; i < TailBones.Length; i++)
                    r.Rot(TailBones[i], r.up, 5f * Mathf.Sin(ph - 0.6f * i));
                break;
            case Kind.Walk:
                Locomotion(r, ph, A, K, 0f, 0f, 4f, 0f, -4f, 4f, 0f);
                break;
            case Kind.Sneak:
                Locomotion(r, ph, A, K, -42f, 72f, 30f, -10f, -22f, 2f, 12f);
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

    // ================================== baking =======================================

    static AnimationClip Bake(Transform model, string assetPath, Kind kind, float length, float A, float K)
    {
        var rig = new Rig(model);

        var rots = new Dictionary<string, Quaternion[]>();
        foreach (var n in rig.bone.Keys) rots[n] = new Quaternion[Frames + 1];
        var hipsPos = new Vector3[Frames + 1];

        for (int i = 0; i <= Frames; i++)
        {
            rig.Restore();
            int fi = i == Frames ? 0 : i; // last key repeats the first so the loop is seamless
            float ph = fi * 2f * Mathf.PI / Frames;
            Pose(rig, kind, ph, A, K);
            rig.Ground(kind == Kind.Idle ? 0.012f * Mathf.Sin(ph) : 0f);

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
            SetCurves(clip, path, "m_LocalRotation", length, i => q[i].x, i => q[i].y, i => q[i].z, i => q[i].w);
            if (kv.Key == "Hips")
                SetCurves(clip, path, "m_LocalPosition", length, i => hipsPos[i].x, i => hipsPos[i].y, i => hipsPos[i].z, null);
        }

        clip.EnsureQuaternionContinuity();
        var settings = AnimationUtility.GetAnimationClipSettings(clip);
        settings.loopTime = true;
        AnimationUtility.SetAnimationClipSettings(clip, settings);
        EditorUtility.SetDirty(clip);
        return clip;
    }

    static void SetCurves(AnimationClip clip, string path, string prop, float length,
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
            for (int i = 0; i <= Frames; i++)
                curve.AddKey(new Keyframe(length * i / Frames, c.Value(i)));
            for (int i = 0; i <= Frames; i++) curve.SmoothTangents(i, 0f);
            AnimationUtility.SetEditorCurve(clip, EditorCurveBinding.FloatCurve(path, typeof(Transform), prop + c.Key), curve);
        }
    }

    // ================================ controllers ====================================

    static AnimatorController SetupRexController(AnimationClip idle, AnimationClip walk, AnimationClip sneak)
    {
        var ctrl = AssetDatabase.LoadAssetAtPath<AnimatorController>(RexControllerPath)
                   ?? AnimatorController.CreateAnimatorControllerAtPath(RexControllerPath);
        EnsureParam(ctrl, "Speed", AnimatorControllerParameterType.Float);
        EnsureParam(ctrl, "Sneaking", AnimatorControllerParameterType.Bool);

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

        EditorUtility.SetDirty(ctrl);
        return ctrl;
    }

    static AnimatorController SetupDinoController(AnimationClip idle, AnimationClip walk)
    {
        var ctrl = AssetDatabase.LoadAssetAtPath<AnimatorController>(DinoControllerPath)
                   ?? AnimatorController.CreateAnimatorControllerAtPath(DinoControllerPath);
        EnsureParam(ctrl, "Speed", AnimatorControllerParameterType.Float);

        var sm = ctrl.layers[0].stateMachine;
        var sIdle = GetOrAddState(sm, "Idle");
        var sWalk = GetOrAddState(sm, "Walk");
        sIdle.motion = idle; sWalk.motion = walk;
        sm.defaultState = sIdle;
        ClearTransitions(sm);

        Link(sIdle, sWalk, Cond.Greater("Speed", 0.1f));
        Link(sWalk, sIdle, Cond.Less("Speed", 0.1f));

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

    static Animator AddAnimator(Transform model, RuntimeAnimatorController ctrl)
    {
        var anim = model.GetComponent<Animator>();
        if (anim == null) anim = model.gameObject.AddComponent<Animator>();
        anim.runtimeAnimatorController = ctrl;
        anim.applyRootMotion = false;

        // use the Avatar generated from the model's own FBX (Generic rig)
        var source = PrefabUtility.GetCorrespondingObjectFromOriginalSource(model.gameObject);
        string fbxPath = source != null ? AssetDatabase.GetAssetPath(source) : null;
        if (!string.IsNullOrEmpty(fbxPath))
        {
            foreach (var o in AssetDatabase.LoadAllAssetsAtPath(fbxPath))
            {
                if (o is Avatar av) { anim.avatar = av; break; }
            }
        }
        EditorUtility.SetDirty(anim);
        return anim;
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
