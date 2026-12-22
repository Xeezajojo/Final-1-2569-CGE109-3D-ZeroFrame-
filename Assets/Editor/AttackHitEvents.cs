using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

/// Puts an "OnHitFrame" Animation Event on attack clips, at the frame where the striking part moves fastest
/// (the contact). HitFrameRelay passes it to PlayerMovement / BossBrain, which fire their hitbox on it.
///   player: Attack1-4, the RightHand bone        boss: Strike, whichever bone moves fastest (the pile bunker)
/// Runs by itself after a compile if a clip has no event yet; run it again from the menu after re-exporting.
/// To move an event by hand: select the FBX > Animation tab > Events.
static class AttackHitEvents
{
    const string EventName = "OnHitFrame";

    // model, clip name prefix, bone name suffix (null = fastest of all bones)
    static readonly (string model, string clips, string bone)[] Targets =
    {
        ("Assets/Models/RigboneAnimated.fbx", "Attack", "RightHand"),
        ("Assets/MechModelNMat/FinalToAIRigAnim.fbx", "Strike", null),
    };

    [InitializeOnLoadMethod]
    static void AutoPlace() => EditorApplication.delayCall += () =>
    {
        foreach (var t in Targets)
        {
            var importer = AssetImporter.GetAtPath(t.model) as ModelImporter;
            if (importer && importer.clipAnimations.Any(c => c.name.StartsWith(t.clips) && !c.events.Any(e => e.functionName == EventName))) Place(t);
        }
    };

    [MenuItem("Tools/Combat/Place Attack Hit Events")]
    static void PlaceAll() { foreach (var t in Targets) Place(t); }

    static void Place((string model, string clips, string bone) t)
    {
        var importer = AssetImporter.GetAtPath(t.model) as ModelImporter;
        var model = AssetDatabase.LoadAssetAtPath<GameObject>(t.model);
        if (!importer || !model) { Debug.LogError($"[HitEvents] {t.model} not found"); return; }
        var clips = AssetDatabase.LoadAllAssetsAtPath(t.model).OfType<AnimationClip>()
                                 .Where(c => !c.name.StartsWith("__preview__")).ToDictionary(c => c.name);

        var go = Object.Instantiate(model);
        go.hideFlags = HideFlags.HideAndDontSave;
        try
        {
            var bones = go.GetComponentsInChildren<Transform>();
            if (t.bone != null)
            {
                bones = bones.Where(b => b.name.EndsWith(t.bone)).Take(1).ToArray();
                if (bones.Length == 0) { Debug.LogError($"[HitEvents] no {t.bone} bone in {t.model}"); return; }
            }

            var defs = importer.clipAnimations;
            foreach (var def in defs)
            {
                if (!def.name.StartsWith(t.clips) || !clips.TryGetValue(def.name, out var clip)) continue;
                int frame = FastestFrame(clip, go, bones, out int frames);
                var events = new List<AnimationEvent>(def.events.Where(e => e.functionName != EventName))
                {
                    new AnimationEvent { functionName = EventName, time = (float)frame / frames }   // importer events are normalized 0..1
                };
                def.events = events.ToArray();
                Debug.Log($"[HitEvents] {def.name}: hit on frame {frame}/{frames} ({frame / clip.frameRate:F2}s)");
            }
            importer.clipAnimations = defs;
            importer.SaveAndReimport();
        }
        finally { Object.DestroyImmediate(go); }
    }

    /// Frame (1..frames) ending the step where any of the bones travels farthest: the swing's fastest moment.
    static int FastestFrame(AnimationClip clip, GameObject go, Transform[] bones, out int frames)
    {
        frames = Mathf.Max(1, Mathf.RoundToInt(clip.length * clip.frameRate));
        clip.SampleAnimation(go, 0f);
        var prev = bones.Select(b => b.position).ToArray();
        int best = 1; float bestStep = -1f;
        for (int f = 1; f <= frames; f++)
        {
            clip.SampleAnimation(go, f / clip.frameRate);
            for (int i = 0; i < bones.Length; i++)
            {
                float step = (bones[i].position - prev[i]).sqrMagnitude;
                if (step > bestStep) { bestStep = step; best = f; }
                prev[i] = bones[i].position;
            }
        }
        return best;
    }
}
