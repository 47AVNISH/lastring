using UnityEngine;

namespace LastRing.Unity
{
    /// <summary>Third-person shoulder camera that follows the local player,
    /// with a simple sphere-cast pull-in so it never clips through walls.
    /// Fpp switches to an eye-height first-person camera (body hidden, gun
    /// viewmodel shown — managed by GameManager).</summary>
    public sealed class CameraRig : MonoBehaviour
    {
        public LocalPlayer Target;
        public float Distance = 4.6f;
        public float Shoulder = 0.6f;
        public float Height = 1.55f;
        public float Fov = 72f;

        /// <summary>First-person mode: camera sits at eye height inside the
        /// capsule, no shoulder offset, slightly wider FOV.</summary>
        public bool Fpp;
        public float FovFpp = 78f;

        /// <summary>Aiming down sights: pulls in tight over the shoulder,
        /// narrows the FOV and recentres the aim (CODM-style).</summary>
        public bool Aim;
        public float FovAim = 48f;

        /// <summary>Upward camera kick (degrees) — visual only; firing reads
        /// the camera forward, so the recoil moves the aim with the view.</summary>
        /// <summary>Current (blended) vertical FOV of the camera, in degrees.</summary>
        public float CurrentFov => _cam != null ? _cam.fieldOfView : FovFpp;

        /// <summary>Sprinting: a small FOV kick sells the speed (CODM does the
        /// same at full stick). Ignored while aiming.</summary>
        public bool Sprint;
        public float FovSprint = 80f;

        public float Recoil;
        public float RecoilYaw;

        /// <summary>Distance the camera actually sits behind the player this
        /// frame (after wall pull-in). GameManager hides the third-person body
        /// when this gets too small, instead of filling the screen with the
        /// back of the player's helmet.</summary>
        public float CameraDistance = 4.6f;

        private Camera _cam;
        private float _dist;      // smoothed shoulder distance
        private float _shoulder;  // smoothed shoulder offset
        private float _pivotH = 1.55f; // smoothed pivot height (ADS lifts it)
        private readonly RaycastHit[] _probe = new RaycastHit[24];

        private void Awake()
        {
            _cam = GetComponent<Camera>();
            if (_cam == null) _cam = gameObject.AddComponent<Camera>();
            _cam.fieldOfView = Fov;
            _dist = Distance;
            _shoulder = Shoulder;
            _pivotH = Height;
        }

        public void FollowLate()
        {
            if (Target == null) return;

            Quaternion rot = Quaternion.Euler(Target.Pitch - Recoil,
                Target.Yaw + RecoilYaw, 0f);

            // One FOV blend for every mode: hip → ADS → FPP. Sprint widens the
            // hip view a touch; ADS always wins so the optic stays stable.
            float targetFov = Aim ? FovAim
                : Sprint ? FovSprint
                : (Fpp ? FovFpp : Fov);
            _cam.fieldOfView = Mathf.Lerp(_cam.fieldOfView, targetFov,
                1f - Mathf.Exp(-14f * Time.deltaTime));

            if (Fpp)
            {
                // Eye height 1.62 m (capsule top is 1.8), nudged a touch
                // forward so the near plane never eats the view when the
                // capsule presses against a wall. No pull-in needed: the
                // third-person body is hidden, nothing can occlude us.
                transform.position = Target.transform.position + Vector3.up * 1.62f
                                    + (rot * Vector3.forward) * 0.1f;
                transform.rotation = rot;
                return;
            }

            // Shoulder camera; ADS eases in close and slightly off-centre so
            // the player's own head never fills the zoom (it stays left of
            // the reticle, like CODM's over-the-shoulder aim).
            float blend = 1f - Mathf.Exp(-14f * Time.deltaTime);
            _dist = Mathf.Lerp(_dist, Aim ? 2.5f : Distance, blend);
            _shoulder = Mathf.Lerp(_shoulder, Aim ? 0.62f : Shoulder, blend);
            _pivotH = Mathf.Lerp(_pivotH, Aim ? Height + 0.16f : Height, blend);

            Vector3 pivot = Target.transform.position + Vector3.up * _pivotH
                          + (rot * Vector3.right) * _shoulder;
            Vector3 back = -(rot * Vector3.forward);
            float dist = _dist;

            // Pull in when something is between the camera and the player.
            // The local player's own colliders are ignored — casting from a
            // pivot inside the capsule used to hit SELF and slam the ADS
            // camera 0.6 m into the back of the helmet (the giant blue head
            // in the scope screenshot).
            int n = Physics.SphereCastNonAlloc(pivot, 0.26f, back, _probe, _dist,
                ~((1 << 8) | (1 << 9)), QueryTriggerInteraction.Ignore);
            float nearest = _dist;
            for (int i = 0; i < n; i++)
            {
                var h = _probe[i];
                if (h.collider == null) continue;
                if (h.collider.transform.IsChildOf(Target.transform)) continue;
                if (h.distance < nearest) nearest = h.distance;
            }
            if (nearest < _dist) dist = Mathf.Max(0.75f, nearest - 0.15f);

            transform.position = pivot + back * dist;
            transform.rotation = rot;
            CameraDistance = dist;
        }

        public void LookAt(Vector3 point)
        {
            transform.LookAt(point);
        }
    }
}
