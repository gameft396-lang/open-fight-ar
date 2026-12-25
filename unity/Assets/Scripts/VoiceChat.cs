using System;
using System.Collections.Generic;
using UnityEngine;

namespace OpenFight
{
    /// <summary>
    /// v20 free push-to-talk voice: mic PCM16 8kHz mono chunks relayed
    /// through the existing free Cloudflare room server (type "voice").
    /// No paid service, no card. Hold the VOICE button to talk.
    /// </summary>
    public class VoiceChat : MonoBehaviour
    {
        private const int Rate = 8000;
        private AudioClip _micClip;
        private string _micDevice;
        private int _lastPos;
        private bool _talking;
        private AudioSource _speaker;
        private readonly Queue<float[]> _playQueue = new Queue<float[]>();

        public static VoiceChat Ensure()
        {
            var existing = FindAnyObjectByType<VoiceChat>();
            if (existing != null) return existing;
            return new GameObject("VoiceChat").AddComponent<VoiceChat>();
        }

        private void Awake()
        {
            _speaker = gameObject.AddComponent<AudioSource>();
            _speaker.playOnAwake = false;
            MultiplayerClient.Ensure().OnVoice += OnVoiceReceived;
        }

        public void StartTalking()
        {
            if (_talking) return;
            if (!Application.HasUserAuthorization(UserAuthorization.Microphone))
            {
                StartCoroutine(RequestMic());
                return;
            }
            BeginMic();
        }

        private System.Collections.IEnumerator RequestMic()
        {
            yield return Application.RequestUserAuthorization(UserAuthorization.Microphone);
            if (Application.HasUserAuthorization(UserAuthorization.Microphone))
                BeginMic();
        }

        private void BeginMic()
        {
            if (Microphone.devices.Length == 0) return;
            _micDevice = Microphone.devices[0];
            _micClip = Microphone.Start(_micDevice, true, 2, Rate);
            _lastPos = 0;
            _talking = true;
        }

        public void StopTalking()
        {
            if (!_talking) return;
            _talking = false;
            SendChunk(); // flush tail
            if (_micDevice != null) Microphone.End(_micDevice);
        }

        private float _chunkTimer;
        private void Update()
        {
            if (_talking)
            {
                _chunkTimer += Time.deltaTime;
                if (_chunkTimer >= 0.25f) { _chunkTimer = 0f; SendChunk(); }
            }
            if (!_speaker.isPlaying && _playQueue.Count > 0)
            {
                float[] samples = _playQueue.Dequeue();
                var clip = AudioClip.Create("voice", samples.Length, 1, Rate, false);
                clip.SetData(samples, 0);
                _speaker.clip = clip;
                _speaker.Play();
            }
        }

        private void SendChunk()
        {
            if (_micClip == null) return;
            int pos = Microphone.GetPosition(_micDevice);
            int total = _micClip.samples;
            int count = pos >= _lastPos ? pos - _lastPos : total - _lastPos + pos;
            if (count <= 0) return;
            var data = new float[count];
            // read wrapping in two parts if needed
            if (pos >= _lastPos) _micClip.GetData(data, _lastPos);
            else
            {
                var a = new float[total - _lastPos];
                var b = new float[pos];
                _micClip.GetData(a, _lastPos);
                _micClip.GetData(b, 0);
                Array.Copy(a, data, a.Length);
                Array.Copy(b, 0, data, a.Length, b.Length);
            }
            _lastPos = pos;
            var pcm = new byte[count * 2];
            for (int i = 0; i < count; i++)
            {
                short v = (short)Mathf.Clamp(data[i] * 32767f, -32768f, 32767f);
                pcm[i * 2] = (byte)(v & 0xFF);
                pcm[i * 2 + 1] = (byte)((v >> 8) & 0xFF);
            }
            MultiplayerClient.Ensure().SendVoice(Convert.ToBase64String(pcm));
        }

        private void OnVoiceReceived(string fromId, string base64)
        {
            if (string.IsNullOrEmpty(base64)) return;
            try
            {
                byte[] pcm = Convert.FromBase64String(base64);
                var samples = new float[pcm.Length / 2];
                for (int i = 0; i < samples.Length; i++)
                {
                    short v = (short)(pcm[i * 2] | (pcm[i * 2 + 1] << 8));
                    samples[i] = v / 32768f;
                }
                if (_playQueue.Count < 40) _playQueue.Enqueue(samples);
            }
            catch (Exception e)
            { Debug.LogWarning("[OpenFight] voice decode: " + e.Message); }
        }
    }
}
