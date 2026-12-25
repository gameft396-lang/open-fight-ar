# Open Fight (Unity) v3.0 / code 21

AR battle arena by Zobayer. Solo drone waves offline, private room-code
multiplayer with friends, QUICK PLAY public online matchmaking, voice chat
(push-to-talk), person detection (consenting/private play only).

- Unity source scripts: `unity/Assets/Scripts`, `unity/Assets/Editor`
  (binary art/model assets are kept locally; this snapshot is code-only,
  no keys/keystore/secrets).
- Free multiplayer server: `server/worker.js` (Cloudflare Worker +
  Durable Object, deployed as open-fight-server).
- Updates: game checks `version.json` on main, downloads the Release APK
  and installs over the previous version (same signing).
- Based on OpenLightWars AR by HrshD1eux (MIT License).
- Glove model created with Meshy – CC BY 4.0 License.
