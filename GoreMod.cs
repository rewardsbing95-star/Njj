using System;
using System.Collections.Generic;
using BoneLib;
using BoneLib.BoneMenu;
using HarmonyLib;
using Il2CppSLZ.Marrow;
using Il2CppSLZ.Marrow.AI;
using Il2CppSLZ.Marrow.Combat;
using MelonLoader;
using UnityEngine;

[assembly: MelonInfo(typeof(GoreMod.Core), "GoreMod", "0.1.0", "You")]
[assembly: MelonGame("Stress Level Zero", "BONELAB")]

namespace GoreMod
{
    public class Core : MelonMod
    {
        public static bool Enabled = true;
        public static float BreakForce = 12f, SeverForce = 30f, BladeBonus = 3f;
        const int MaxDecals = 150; // kept low for Quest

        static readonly Queue<GameObject> Decals = new Queue<GameObject>();
        static readonly List<Wound> Wounds = new List<Wound>();
        static readonly HashSet<int> Tracked = new HashSet<int>();
        static readonly Dictionary<Transform, float> Jaws = new Dictionary<Transform, float>();
        static readonly HandBlood Left = new HandBlood(), Right = new HandBlood();
        static Material _blood, _flesh, _bone;
        float _nextScan;

        class Wound { public Transform At; public float Until, Next; }
        class HandBlood { public float Amount; public Vector3 Last; public List<GameObject> Stains = new List<GameObject>(); }

        public override void OnInitializeMelon()
        {
            Page page = Page.Root.CreatePage("Gore", Color.red);
            page.CreateBool("Enabled", Color.white, Enabled, v => Enabled = v);
            page.CreateFloat("Break force", Color.white, BreakForce, 2f, 2f, 100f, v => BreakForce = v);
            page.CreateFloat("Sever force", Color.white, SeverForce, 5f, 5f, 200f, v => SeverForce = v);
            page.CreateFunction("Clean up blood", Color.cyan, Clean);
            Hooking.OnLevelUnloaded += Reset;
        }

        static void Reset()
        {
            Clean();
            Wounds.Clear(); Tracked.Clear(); Jaws.Clear();
        }

        static void Clean()
        {
            while (Decals.Count > 0) { var d = Decals.Dequeue(); if (d != null) UnityEngine.Object.Destroy(d); }
            foreach (var h in new[] { Left, Right })
            {
                foreach (var s in h.Stains) if (s != null) UnityEngine.Object.Destroy(s);
                h.Stains.Clear(); h.Amount = 0;
            }
        }

        static Material Mat(Color c)
        {
            Shader s = Shader.Find("Universal Render Pipeline/Lit");
            if (s == null) s = Shader.Find("Universal Render Pipeline/Unlit");
            if (s == null) s = Shader.Find("Sprites/Default");
            Material m;
            if (s != null) m = new Material(s);
            else
            {
                // Stripped shaders: borrow the default material from a primitive.
                var temp = GameObject.CreatePrimitive(PrimitiveType.Cube);
                m = new Material(temp.GetComponent<Renderer>().sharedMaterial);
                UnityEngine.Object.Destroy(temp);
            }
            Setup(m, c);
            return m;
        }
        static void Setup(Material m, Color c)
        {
            m.color = c; m.hideFlags = HideFlags.DontUnloadUnusedAsset;
            if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", c);
            if (m.HasProperty("_Smoothness")) m.SetFloat("_Smoothness", 0.85f);
        }
        static Material Blood => _blood != null ? _blood : _blood = Mat(new Color(0.25f, 0f, 0f));
        static Material Flesh => _flesh != null ? _flesh : _flesh = Mat(new Color(0.45f, 0.06f, 0.05f));
        static Material Bone => _bone != null ? _bone : _bone = Mat(new Color(0.85f, 0.8f, 0.65f));

        // Irregular blob lying flat on a surface, so no textures are needed.
        public static GameObject Splat(Vector3 point, Vector3 normal, float radius, Transform parent)
        {
            const int n = 14;
            var verts = new Vector3[n + 1];
            var tris = new int[n * 3];
            for (int i = 0; i < n; i++)
            {
                float a = i * Mathf.PI * 2f / n;
                float r = radius * UnityEngine.Random.Range(0.45f, 1.25f);
                verts[i + 1] = new Vector3(Mathf.Cos(a) * r, Mathf.Sin(a) * r, 0f);
                tris[i * 3] = 0;
                tris[i * 3 + 1] = (i + 1) % n + 1;
                tris[i * 3 + 2] = i + 1;
            }
            var mesh = new Mesh();
            mesh.vertices = verts;
            mesh.triangles = tris;
            mesh.RecalculateNormals();

            var go = new GameObject("GoreSplat");
            go.AddComponent<MeshFilter>().mesh = mesh;
            go.AddComponent<MeshRenderer>().material = Blood;
            go.transform.position = point + normal * UnityEngine.Random.Range(0.002f, 0.006f);
            go.transform.rotation = Quaternion.LookRotation(-normal);
            if (parent != null) go.transform.SetParent(parent, true);

            Decals.Enqueue(go);
            while (Decals.Count > MaxDecals) { var old = Decals.Dequeue(); if (old != null) UnityEngine.Object.Destroy(old); }
            return go;
        }

        public static void Spray(Vector3 from, int count)
        {
            for (int i = 0; i < count; i++)
            {
                Vector3 dir = (UnityEngine.Random.onUnitSphere + Vector3.down * 0.4f).normalized;
                if (Physics.Raycast(from, dir, out RaycastHit hit, 2.5f, ~0, QueryTriggerInteraction.Ignore))
                    Splat(hit.point, hit.normal, UnityEngine.Random.Range(0.02f, 0.09f),
                        hit.rigidbody != null ? hit.transform : null);
            }
            if (!Player.HandsExist) return;
            Stain(Left, Player.LeftHand, from);
            Stain(Right, Player.RightHand, from);
        }

        public static void Bleed(Transform at, float seconds) =>
            Wounds.Add(new Wound { At = at, Until = Time.time + seconds });

        public static void BreakJaw(Transform jaw) => Jaws[jaw] = UnityEngine.Random.Range(20f, 35f);

        public static GameObject Chunk(PrimitiveType type, Vector3 pos, Quaternion rot, Vector3 size, bool bone)
        {
            var go = GameObject.CreatePrimitive(type);
            go.transform.position = pos;
            go.transform.rotation = rot;
            go.transform.localScale = size;
            go.GetComponent<Renderer>().material = bone ? Bone : Flesh;
            go.AddComponent<Rigidbody>().mass = 1.5f;
            Decals.Enqueue(go);
            return go;
        }

        static void Stain(HandBlood h, Hand hand, Vector3 source)
        {
            if (Vector3.Distance(hand.transform.position, source) > 1f) return;
            h.Amount = 1f;
            if (h.Stains.Count >= 10) return;
            for (int i = 0; i < 4; i++)
            {
                Vector3 n = UnityEngine.Random.onUnitSphere;
                h.Stains.Add(Splat(hand.transform.position + n * 0.04f, n, 0.018f, hand.transform));
            }
        }

        static void Smear(HandBlood h, Hand hand)
        {
            Vector3 p = hand.transform.position;
            foreach (var w in Wounds)
                if (w.At != null && Vector3.Distance(w.At.position, p) < 0.15f) Stain(h, hand, p);

            if (h.Amount <= 0f || Vector3.Distance(p, h.Last) < 0.03f) return;
            Transform rig = Player.RigManager.transform;
            Transform t = hand.transform;
            foreach (var dir in new[] { t.forward, -t.forward, t.right, -t.right, t.up, -t.up })
            {
                foreach (var hit in Physics.RaycastAll(p, dir, 0.11f, ~0, QueryTriggerInteraction.Ignore))
                {
                    if (hit.transform.IsChildOf(rig)) continue;
                    Splat(hit.point, hit.normal, 0.02f + 0.03f * h.Amount,
                        hit.rigidbody != null ? hit.transform : null);
                    h.Last = p;
                    h.Amount -= 0.02f;
                    return;
                }
            }
        }

        public override void OnUpdate()
        {
            if (!Enabled || !Player.HandsExist) return;

            if (Time.time > _nextScan)
            {
                _nextScan = Time.time + 2f;
                foreach (var brain in UnityEngine.Object.FindObjectsOfType<AIBrain>()) Track(brain);
            }

            for (int i = Wounds.Count - 1; i >= 0; i--)
            {
                var w = Wounds[i];
                if (w.At == null || Time.time > w.Until) { Wounds.RemoveAt(i); continue; }
                if (Time.time < w.Next) continue;
                w.Next = Time.time + 0.15f;
                Vector3 from = w.At.position + UnityEngine.Random.insideUnitSphere * 0.05f;
                foreach (var hit in Physics.RaycastAll(from, Vector3.down, 4f, ~0, QueryTriggerInteraction.Ignore))
                {
                    if (hit.rigidbody != null) continue; // drip onto the level, not the body
                    Splat(hit.point, hit.normal, UnityEngine.Random.Range(0.015f, 0.06f), null);
                    break;
                }
            }

            Smear(Left, Player.LeftHand);
            Smear(Right, Player.RightHand);
        }

        // After animation, so the broken jaw stays hanging.
        public override void OnLateUpdate()
        {
            foreach (var j in Jaws)
                if (j.Key != null) j.Key.localRotation *= Quaternion.Euler(j.Value, j.Value * 0.3f, 0f);
        }

        static void Track(AIBrain brain)
        {
            if (!Tracked.Add(brain.GetInstanceID())) return;
            var bones = new List<Transform>();
            foreach (var smr in brain.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                foreach (var b in smr.bones) if (b != null) bones.Add(b);

            var bodies = brain.GetComponentsInChildren<Rigidbody>(true);
            foreach (var rb in bodies)
            {
                var limb = rb.gameObject.AddComponent<Limb>();
                limb.Brain = brain;
                limb.Body = rb;
                limb.Joint = rb.GetComponent<ConfigurableJoint>();
                limb.All = bodies;
                limb.Bones = bones;
            }
            MelonLogger.Msg($"Gore ready on {brain.name}: {bodies.Length} bodies, {bones.Count} bones");
        }
    }

    [RegisterTypeInIl2Cpp]
    public class Limb : MonoBehaviour
    {
        public Limb(IntPtr ptr) : base(ptr) { }

        public AIBrain Brain;
        public Rigidbody Body;
        public ConfigurableJoint Joint;
        public Rigidbody[] All;
        public List<Transform> Bones;

        bool _broken, _severed;
        float _cooldown;
        Transform _hidden;
        Vector3 _scale;
        readonly List<Collider> _off = new List<Collider>();

        void OnCollisionEnter(Collision c)
        {
            if (!Core.Enabled || Body == null || c.contacts.Length == 0) return;
            if (c.transform.IsChildOf(Brain.transform)) return;

            string other = c.gameObject.name.ToLower();
            bool blade = other.Contains("knife") || other.Contains("sword") || other.Contains("axe")
                         || other.Contains("katana") || other.Contains("machete") || other.Contains("cleaver");
            float force = c.impulse.magnitude;
            if (blade && c.relativeVelocity.magnitude > 2f) force *= Core.BladeBonus;
            Hit(force, c.contacts[0].point);
        }

        public void Hit(float force, Vector3 point)
        {
            if (_severed || Time.time < _cooldown || force < Core.BreakForce) return;
            _cooldown = Time.time + 0.25f;

            var health = Brain.behaviour != null ? Brain.behaviour.health : null;
            if (health != null) health.TakeDamage(1, new Attack { damage = force });

            Core.Spray(point, 6);
            Core.Bleed(transform, 8f);

            string n = name.ToLower();
            if (n.Contains("head")) TryBreakJaw();
            bool limb = n.Contains("head") || n.Contains("arm") || n.Contains("hand")
                        || n.Contains("leg") || n.Contains("foot") || n.Contains("elbow") || n.Contains("knee");

            if (force >= Core.SeverForce && limb && Joint != null) Sever();
            else Break();
        }

        void TryBreakJaw()
        {
            foreach (var b in Bones)
                if (b.name.ToLower().Contains("jaw")) { Core.BreakJaw(b); return; }
        }

        void Break()
        {
            if (Joint == null) return;
            _broken = true;
            Joint.angularXMotion = Joint.angularYMotion = Joint.angularZMotion = ConfigurableJointMotion.Free;
            Loosen();
        }

        void Loosen()
        {
            var limp = new JointDrive();
            Joint.slerpDrive = limp;
            Joint.angularXDrive = limp;
            Joint.angularYZDrive = limp;
        }

        // The NPC's controller keeps restoring muscle strength, so keep it limp.
        void FixedUpdate()
        {
            if (_broken && Joint != null) Loosen();
        }

        void Sever()
        {
            _severed = true;

            float best = 0.25f;
            foreach (var b in Bones)
            {
                float d = Vector3.Distance(b.position, transform.position);
                if (d < best) { best = d; _hidden = b; }
            }
            if (_hidden == null) { Break(); return; }
            _scale = _hidden.localScale;
            _hidden.localScale = Vector3.one * 0.001f;

            // Turn off collision on this part and everything jointed below it.
            foreach (var rb in All)
            {
                var walk = rb;
                for (int i = 0; i < 8 && walk != null; i++)
                {
                    if (walk.Pointer == Body.Pointer)
                    {
                        foreach (var col in rb.GetComponents<Collider>())
                            if (col.enabled) { col.enabled = false; _off.Add(col); }
                        break;
                    }
                    var j = walk.GetComponent<ConfigurableJoint>();
                    walk = j != null ? j.connectedBody : null;
                }
            }

            bool head = name.ToLower().Contains("head");
            var size = head ? Vector3.one * 0.2f : new Vector3(0.11f, 0.17f, 0.11f);
            var piece = Core.Chunk(head ? PrimitiveType.Sphere : PrimitiveType.Capsule,
                transform.position, transform.rotation, size, false);
            piece.GetComponent<Rigidbody>().velocity = Body.velocity + UnityEngine.Random.onUnitSphere * 2f;
            Core.Bleed(piece.transform, 6f);

            for (int i = 0; i < 3; i++)
                Core.Chunk(PrimitiveType.Cube, transform.position, UnityEngine.Random.rotation,
                    new Vector3(0.02f, 0.02f, 0.07f), true);

            Core.Bleed(Joint.connectedBody != null ? Joint.connectedBody.transform : transform, 20f);
            Core.Spray(transform.position, 25);

            var health = Brain.behaviour != null ? Brain.behaviour.health : null;
            if (health != null && head) health.TakeDamage(1, new Attack { damage = 10000f });
        }

        // NPCs are pooled: put them back together before reuse.
        void OnDisable()
        {
            if (_hidden != null) _hidden.localScale = _scale;
            foreach (var col in _off) if (col != null) col.enabled = true;
            _off.Clear();
            _hidden = null;
            _severed = _broken = false;
        }
    }

    // Bullets are not physics objects, so raycast from the muzzle on each shot.
    [HarmonyPatch(typeof(Gun), nameof(Gun.OnFire))]
    static class GunPatch
    {
        static void Postfix(Gun __instance)
        {
            var muzzle = __instance.firePointTransform;
            if (!Core.Enabled || muzzle == null) return;
            if (!Physics.Raycast(muzzle.position, muzzle.forward, out RaycastHit hit, 60f, ~0,
                    QueryTriggerInteraction.Ignore)) return;
            var limb = hit.collider.GetComponentInParent<Limb>();
            if (limb != null) limb.Hit(Core.BreakForce * 1.5f, hit.point);
        }
    }
}
