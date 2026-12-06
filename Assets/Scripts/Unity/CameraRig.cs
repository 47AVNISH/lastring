using UnityEngine;

namespace LastRing.Unity
{
    /// <summary>Third-person shoulder camera that follows the local player,
    /// with a simple sphere-cast pull-in so it never clips through walls.</summary>
    public sealed class CameraRig : MonoBehaviour
    {
        public LocalPlayer Target;
        public float Distance = 4.6f;
        public float Shoulder = 0.6f;
        public float Height = 1.55f;
        public float Fov = 72f;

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
