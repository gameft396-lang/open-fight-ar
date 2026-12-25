using System.Text;
using UnityEngine;
using UnityEngine.UI;

namespace OpenFight
{
    /// <summary>
    /// Sector 1/2 test: is the Tecno SPARK 50 5G gyroscope real or virtual?
    /// Claude's warning: spec sheets list only a virtual gyro, which can make
    /// aiming laggy/jittery. Run this on the phone, turn quickly left/right and
    /// watch rotationRate: a real gyro reacts instantly and smoothly; a virtual
    /// one jumps, lags, or barely moves. "Supported: True" alone proves nothing.
    /// Requires Project Settings > Player > Active Input Handling = Both (or Old).
    /// </summary>
    public class GyroProbe : MonoBehaviour
    {
        public Text outputText;
        [Tooltip("Seconds between screen updates.")]
        public float updateInterval = 0.2f;

        public bool IsSupported => SystemInfo.supportsGyroscope;
        public Quaternion Attitude => IsSupported ? Input.gyro.attitude : Quaternion.identity;

        private float _timer;
        private float _maxRotationRate;
        private Quaternion _baseline = Quaternion.identity;
        private bool _hasBaseline;
        private readonly StringBuilder _sb = new StringBuilder(512);

        private void Start()
        {
            if (SystemInfo.supportsGyroscope)
                Input.gyro.enabled = true;
            Input.compass.enabled = true;
            ResetBaseline();
        }

        /// <summary>Call from a UI button before a drift test: hold still, tap, turn, come back.</summary>
        public void ResetBaseline()
        {
            _baseline = Attitude;
            _hasBaseline = IsSupported;
            _maxRotationRate = 0f;
        }

        private void Update()
        {
            if (IsSupported)
            {
                float rate = Input.gyro.rotationRate.magnitude;
                if (rate > _maxRotationRate) _maxRotationRate = rate;
            }

            _timer += Time.unscaledDeltaTime;
            if (_timer < updateInterval) return;
            _timer = 0f;
            Refresh();
        }

        private void Refresh()
        {
            _sb.Length = 0;
            _sb.AppendLine("== GYRO PROBE ==");
            _sb.Append("Supported: ").AppendLine(SystemInfo.supportsGyroscope ? "True" : "False");

            if (SystemInfo.supportsGyroscope)
            {
                Gyroscope gyro = Input.gyro;
                _sb.Append("Enabled: ").AppendLine(gyro.enabled ? "True" : "False");
                AppendVector("rotationRate (rad/s)", gyro.rotationRate);
                AppendVector("rotationRateUnbiased", gyro.rotationRateUnbiased);
                AppendVector("gravity", gyro.gravity);
                AppendVector("userAcceleration", gyro.userAcceleration);
                Vector3 euler = gyro.attitude.eulerAngles;
                _sb.Append("attitude euler: ")
                   .Append(euler.x.ToString("F1")).Append(", ")
                   .Append(euler.y.ToString("F1")).Append(", ")
                   .AppendLine(euler.z.ToString("F1"));
                _sb.Append("max rotationRate: ").AppendLine(_maxRotationRate.ToString("F2"));
                if (_hasBaseline)
                {
                    float drift = Quaternion.Angle(_baseline, gyro.attitude);
                    _sb.Append("angle from baseline: ").Append(drift.ToString("F1")).AppendLine(" deg");
                }
            }
            else
            {
                _sb.AppendLine("No gyroscope reported by this phone.");
                _sb.AppendLine("Fallback aiming (accelerometer + compass) will be needed.");
            }

            AppendVector("accelerometer", Input.acceleration);
            _sb.Append("compass heading: ").AppendLine(Input.compass.trueHeading.ToString("F1"));
            _sb.Append("device: ").AppendLine(SystemInfo.deviceModel);
            _sb.Append("graphics: ").AppendLine(SystemInfo.graphicsDeviceName);

            string text = _sb.ToString();
            if (outputText != null)
                outputText.text = text;
        }

        private void AppendVector(string label, Vector3 v)
        {
            _sb.Append(label).Append(": ")
               .Append(v.x.ToString("F3")).Append(", ")
               .Append(v.y.ToString("F3")).Append(", ")
               .AppendLine(v.z.ToString("F3"));
        }
    }
}
