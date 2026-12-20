using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;

namespace CoinJumper.Scripts
{
    public class Bouncy : MonoBehaviour
    {
        private const float MinSpeed = 0f;
        private const float MaxSpeed = 800f;
        private const float SkinWidth = 0.02f;
        private const int MaxSubBounces = 4;

        private static readonly Type CustomGravityType = Type.GetType("CustomGravity, Assembly-CSharp");
        private static readonly PropertyInfo CustomGravityVecProp = CustomGravityType?.GetProperty("gravity");
        private static readonly PropertyInfo CustomGravityUseProp = CustomGravityType?.GetProperty("useGravity");

        private static PhysicMaterial _bouncyMaterial;
        private static LayerMask _collisionMask;
        private static bool _maskInitialized;

        public GameObject audioObjectPrefab;
        public GameObject flashPrefab;
        public Action<int> OnBounce;

        private Rigidbody _rb;
        private Coin _coin;
        private Behaviour _customGravity;
        private readonly List<(Collider col, PhysicMaterial origMat)> _physicalColliders = new();

        private int _bounceCount;
        private bool _bouncedThisStep;
        private Vector3 _preStepPostGravityVelocity;

        private static PhysicMaterial GetBouncyMaterial()
        {
            if (_bouncyMaterial == null)
            {
                _bouncyMaterial = new PhysicMaterial("CoinJumperBouncy")
                {
                    bounciness = 1f,
                    dynamicFriction = 0f,
                    staticFriction = 0f,
                    bounceCombine = PhysicMaterialCombine.Maximum,
                    frictionCombine = PhysicMaterialCombine.Minimum
                };
            }

            return _bouncyMaterial;
        }

        private static LayerMask GetCollisionMask()
        {
            if (!_maskInitialized)
            {
                int mask = ~LayerMaskDefaults.Get(LMD.Player);
                int portalLayer = LayerMask.NameToLayer("Portal");
                if (portalLayer >= 0)
                {
                    mask &= ~(1 << portalLayer);
                }

                _collisionMask = mask;
                _maskInitialized = true;
            }

            return _collisionMask;
        }

        private void Awake()
        {
            _rb = GetComponent<Rigidbody>();
            _coin = GetComponent<Coin>();

            if (_rb != null)
            {
                _rb.sleepThreshold = 0f;
                _rb.interpolation = RigidbodyInterpolation.Interpolate;
                _rb.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
            }

            var mat = GetBouncyMaterial();
            foreach (var col in GetComponents<Collider>())
            {
                if (col == null || col.isTrigger) continue;
                _physicalColliders.Add((col, col.sharedMaterial));
                col.sharedMaterial = mat;
            }
        }

        private void OnDestroy()
        {
            foreach (var (col, origMat) in _physicalColliders)
            {
                if (col != null)
                {
                    col.sharedMaterial = origMat;
                }
            }

            _physicalColliders.Clear();
        }

        private Vector3 GetEffectiveGravity()
        {
            if (CustomGravityType != null)
            {
                if (_customGravity == null)
                {
                    _customGravity = GetComponent(CustomGravityType) as Behaviour;
                }

                if (_customGravity != null && _customGravity.enabled)
                {
                    bool useGrav = CustomGravityUseProp != null && (bool)CustomGravityUseProp.GetValue(_customGravity);
                    return useGrav && CustomGravityVecProp != null
                        ? (Vector3)CustomGravityVecProp.GetValue(_customGravity)
                        : Vector3.zero;
                }
            }

            return _rb.useGravity ? Physics.gravity : Vector3.zero;
        }

        private bool TryResolveOverlap(Collider other, float skin, out Vector3 normal, out Vector3 hitPoint)
        {
            normal = Vector3.zero;
            hitPoint = _rb.position;

            foreach (var (col, _) in _physicalColliders)
            {
                if (col == null || !col.enabled) continue;

                if (Physics.ComputePenetration(
                        col, _rb.position, _rb.rotation,
                        other, other.transform.position, other.transform.rotation,
                        out Vector3 depDir, out float depDist))
                {
                    _rb.position += depDir * (depDist + skin);
                    normal = depDir;
                    hitPoint = _rb.position - depDir * skin;
                    return true;
                }
            }

            return false;
        }

        private void FixedUpdate()
        {
            if (_rb == null || _rb.isKinematic || (_coin != null && _coin.shot)) return;

            _bouncedThisStep = false;

            float dt = Time.fixedDeltaTime;
            Vector3 gravity = GetEffectiveGravity();
            float gMag = gravity.magnitude;
            Vector3 gDir = gMag > 1e-6f ? gravity / gMag : Vector3.zero;
            float skin = Mathf.Max(SkinWidth, Physics.defaultContactOffset * 2f);
            float maxBackoff = skin * 4f;
            LayerMask mask = GetCollisionMask();

            for (int iter = 0; iter < MaxSubBounces; iter++)
            {
                Vector3 v0 = _rb.velocity;
                float speed0 = v0.magnitude;
                if (speed0 > MaxSpeed)
                {
                    v0 = (v0 / speed0) * MaxSpeed;
                    _rb.velocity = v0;
                }

                Vector3 v1 = v0 + gravity * dt;
                float speed1 = v1.magnitude;
                if (speed1 < 0.01f) break;

                Vector3 dir = v1 / speed1;
                float distFrame = speed1 * dt;

                RaycastHit[] hits = _rb.SweepTestAll(dir, distFrame + maxBackoff, QueryTriggerInteraction.Ignore);
                if (hits == null || hits.Length == 0) break;

                Array.Sort(hits, (x, y) => x.distance.CompareTo(y.distance));

                bool bouncedThisIter = false;
                foreach (var t in hits)
                {
                    if (t.collider == null || t.transform == transform || t.rigidbody == _rb) continue;
                    if (((1 << t.collider.gameObject.layer) & mask) == 0) continue;

                    Vector3 p0 = _rb.position;
                    Vector3 normal = t.normal;
                    Vector3 hitPoint = t.point;
                    float moveDist;

                    if (t.distance <= 0f && t.point == Vector3.zero)
                    {
                        if (!TryResolveOverlap(t.collider, skin, out normal, out hitPoint)) continue;
                        p0 = _rb.position;
                        moveDist = 0f;
                    }
                    else
                    {
                        float dirDotN = Vector3.Dot(dir, normal);
                        if (dirDotN >= -1e-4f) continue;

                        float cosInc = Mathf.Max(0.1f, -dirDotN);
                        float backoff = Mathf.Min(skin / cosInc, maxBackoff);
                        if (t.distance > distFrame + backoff) continue;

                        moveDist = Mathf.Max(0f, t.distance - backoff);
                    }

                    Vector3 pHit = p0 + dir * moveDist;
                    Vector3 dp = pHit - p0;
                    float tHit = Mathf.Clamp(moveDist / speed1, 0f, dt);

                    Vector3 vMid0 = v0 + 0.5f * dt * gravity;
                    Vector3 vIn;
                    if (gMag > 1e-6f)
                    {
                        float vg0 = Vector3.Dot(vMid0, gDir);
                        Vector3 vPerp = vMid0 - vg0 * gDir;
                        float dhG = Vector3.Dot(dp, gDir);
                        float vgSq = Mathf.Max(0f, vg0 * vg0 + 2f * gMag * dhG);
                        float vgEst = vg0 + gMag * tHit;
                        float vgSign = Mathf.Abs(vgEst) > 1e-5f ? Mathf.Sign(vgEst) : (vg0 >= 0f ? 1f : -1f);
                        vIn = vPerp + (vgSign * Mathf.Sqrt(vgSq)) * gDir;
                    }
                    else
                    {
                        vIn = vMid0;
                    }

                    if (Vector3.Dot(vIn, normal) >= 0f)
                    {
                        if (Vector3.Dot(v1, normal) >= 0f) continue;
                        vIn = v1;
                    }

                    Vector3 reflected = Vector3.Reflect(vIn, normal);
                    float refSpeed = reflected.magnitude;
                    float mult = Plugin.BounceMultiplierValue;
                    float newSpeed = Mathf.Clamp(refSpeed * mult, MinSpeed, MaxSpeed);
                    Vector3 vMidOut = refSpeed > 1e-6f ? (reflected / refSpeed) * newSpeed : Vector3.zero;

                    if (mult < 1f)
                    {
                        float gn = Mathf.Max(0f, -Vector3.Dot(gravity, normal));
                        float outN = Vector3.Dot(vMidOut, normal);
                        if (outN < gn * dt * 1.5f)
                        {
                            _rb.position = pHit;
                            _rb.velocity = vMidOut - outN * normal;
                            _bouncedThisStep = true;
                            bouncedThisIter = false;
                            break;
                        }
                    }

                    _rb.position = pHit;
                    _rb.velocity = vMidOut - 0.5f * dt * gravity;
                    _bouncedThisStep = true;
                    bouncedThisIter = true;

                    TriggerBounceEffects(hitPoint, normal);
                    if (!enabled || (_coin != null && _coin.shot)) return;

                    break;
                }

                if (!bouncedThisIter) break;
            }

            _preStepPostGravityVelocity = _rb.velocity + gravity * dt;
        }

        private void OnCollisionEnter(Collision collision)
        {
            if (_bouncedThisStep || !enabled || _rb == null || _rb.isKinematic || (_coin != null && _coin.shot)) return;
            if (collision.contactCount == 0) return;
            if (((1 << collision.gameObject.layer) & GetCollisionMask()) == 0) return;

            Vector3 normalSum = Vector3.zero;
            for (int i = 0; i < collision.contactCount; i++)
            {
                normalSum += collision.GetContact(i).normal;
            }

            if (normalSum.sqrMagnitude < 1e-6f) return;
            Vector3 normal = normalSum.normalized;

            Vector3 vIn = _preStepPostGravityVelocity;
            if (Vector3.Dot(vIn, normal) >= -0.01f) return;

            Vector3 reflected = Vector3.Reflect(vIn, normal);
            float refSpeed = reflected.magnitude;
            float mult = Plugin.BounceMultiplierValue;
            float newSpeed = Mathf.Clamp(refSpeed * mult, MinSpeed, MaxSpeed);
            Vector3 vOut = refSpeed > 1e-6f ? (reflected / refSpeed) * newSpeed : Vector3.zero;

            if (mult < 1f)
            {
                Vector3 gravity = GetEffectiveGravity();
                float gn = Mathf.Max(0f, -Vector3.Dot(gravity, normal));
                float outN = Vector3.Dot(vOut, normal);
                if (outN < gn * Time.fixedDeltaTime * 1.5f)
                {
                    _rb.velocity = vOut - outN * normal;
                    _bouncedThisStep = true;
                    return;
                }
            }

            _rb.velocity = vOut;
            _bouncedThisStep = true;
            TriggerBounceEffects(collision.GetContact(0).point, normal);
        }

        private void TriggerBounceEffects(Vector3 point, Vector3 normal)
        {
            if (audioObjectPrefab && Plugin.SoundOnValue)
            {
                Instantiate(audioObjectPrefab, point, Quaternion.LookRotation(normal));
            }

            if (flashPrefab && Plugin.FlashOnValue)
            {
                Instantiate(flashPrefab, point, Quaternion.identity);
            }

            _bounceCount++;
            OnBounce?.Invoke(_bounceCount);
        }
    }
}
