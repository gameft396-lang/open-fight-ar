using UnityEngine;
namespace OpenFight
{
    /// <summary>
    /// v9 gyro aiming: turning the phone rotates the main camera, so
    /// drones/world move across the real-room feed and the crosshair
    /// aims where the phone points (Light Wars style). Attitude-delta
    /// method with roll removed; touch-drag fallback + double-tap
    /// recenter. Only active while playing (GameFlow enables it).
    /// </summary>
    public class GyroAim : MonoBehaviour
    {
        private Camera _cam;
        private Quaternion _q0;
        private bool _calibrated;
        private float _yaw, _pitch;
        private Vector2 _lastTouch;
        private float _lastTapTime;

        private void OnEnable()
        {
            _cam = Camera.main;
            if (_cam == null) _cam = FindAnyObjectByType<Camera>();
            if (SystemInfo.supportsGyroscope) Input.gyro.enabled = true;
            _calibrated = false;
            _yaw = 0f; _pitch = 0f;
            if (_cam != null) _cam.transform.rotation = Quaternion.identity;
        }

        private static Quaternion Convert(Quaternion q)
            => new Quaternion(q.x, q.y, -q.z, -q.w);

        public void Recenter()
        {
            _calibrated = false;
            _yaw = 0f; _pitch = 0f;
        }

        private void Update()
        {
            if (_cam == null) return;
            float sens = PlayerPrefs.GetFloat("of_sensitivity", 1f);

            if (SystemInfo.supportsGyroscope && Input.gyro.enabled)
            {
                Quaternion q = Convert(Input.gyro.attitude);
                if (!_calibrated) { _q0 = q; _calibrated = true; }
                Quaternion delta = q * Quaternion.Inverse(_q0);
                Vector3 fwd = delta * Vector3.forward;
                if (fwd.sqrMagnitude > 0.001f)
                {
                    float targetYaw = Mathf.Atan2(fwd.x, fwd.z) * Mathf.Rad2Deg * sens;
                    float targetPitch = -Mathf.Asin(Mathf.Clamp(fwd.y, -1f, 1f))
                                        * Mathf.Rad2Deg * sens * (PlayerPrefs.GetInt("of_invert_y",0)==1 ? -1f : 1f);
                    _yaw = Mathf.LerpAngle(_yaw, targetYaw, Time.deltaTime * 18f);
                    _pitch = Mathf.Lerp(_pitch,
                        Mathf.Clamp(targetPitch, -55f, 55f), Time.deltaTime * 18f);
                }
            }

            // Touch-drag fallback / fine aim (drag on empty screen area).
            if (Input.touchCount == 1)
            {
                Touch t = Input.GetTouch(0);
                if (t.phase == TouchPhase.Began)
                {
                    _lastTouch = t.position;
                    if (Time.time - _lastTapTime < 0.35f) Recenter();
                    _lastTapTime = Time.time;
                }
                else if (t.phase == TouchPhase.Moved)
                {
                    Vector2 d = t.position - _lastTouch;
                    _lastTouch = t.position;
                    // Only drag-aim from centre area, not AIM/FIRE buttons.
                    if (t.position.x > Screen.width * 0.25f &&
                        t.position.x < Screen.width * 0.75f)
                    {
                        _yaw += d.x * 0.08f * sens;
                        _pitch = Mathf.Clamp(_pitch - d.y * 0.08f * sens, -55f, 55f);
                        _calibrated = false; // gyro re-bases after drag
                    }
                }
            }

            _cam.transform.rotation = Quaternion.Euler(_pitch, _yaw, 0f);
        }
    }
}
