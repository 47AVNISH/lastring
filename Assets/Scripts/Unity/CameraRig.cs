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

        private Camera _cam;

        private void Awake()
        {
            _cam = GetComponent<Camera>();
            if (_cam == null) _cam = gameObject.AddComponent<Camera>();
            _cam.fieldOfView = Fov;
        }

        public void FollowLate()
        {
            if (Target == null) return;

            Quaternion rot = Quaternion.Euler(Target.Pitch, Target.Yaw, 0f);

            if (Fpp)
            {
                // Eye height 1.62 m (capsule top is 1.8), nudged a touch
                // forward so the near plane never eats the view when the
                // capsule presses against a wall. No pull-in needed: the
                // third-person body is hidden, nothing can occlude us.
                transform.position = Target.transform.position + Vector3.up * 1.62f
                                    + (rot * Vector3.forward) * 0.1f;
                transform.rotation = rot;
                if (!Mathf.Approximately(_cam.fieldOfView, FovFpp))
                    _cam.fieldOfView = FovFpp;
                return;
            }

            if (!Mathf.Approximately(_cam.fieldOfView, Fov))
                _cam.fieldOfView = Fov;

            Vector3 pivot = Target.transform.position + Vector3.up * Height
                          + (rot * Vector3.right) * Shoulder;
            Vector3 back = -(rot * Vector3.forward);
            float dist = Distance;

            // Pull in when something is between the camera and the player.
            if (Physics.SphereCast(pivot, 0.28f, back, out RaycastHit hit, Distance,
                    ~((1 << 8) | (1 << 9)), QueryTriggerInteraction.Ignore))
            {
                dist = Mathf.Max(0.6f, hit.distance - 0.15f);
            }

            transform.position = pivot + back * dist;
            transform.rotation = rot;
        }

        public void LookAt(Vector3 point)
        {
            transform.LookAt(point);
        }
    }
}
