# Open Fight

ফোনের camera দিয়ে আসল ঘরেই খেলা AR laser tag game — ফোনটাই বন্দুক, ঘরটাই arena। ARCore লাগে না, তাই Tecno Spark 50 5G-এর মতো ফোনেও চলার জন্য বানানো (Android 8.0+ / minSdk 26)।

## কৃতিত্ব (Attribution)

এই project-টি MIT-licensed open-source **OpenLightWars AR**-এর উপর ভিত্তি করে তৈরি:
- Based on OpenLightWars AR by HrshD1eux (MIT License)
- Original repo: https://github.com/HrshD1eux/open-light-wars-ar
- License: MIT — Copyright (c) 2026 OpenLightWars AR Contributors (দেখুন [LICENSE](./LICENSE))
- 3D weapon model ও CC0 sound-এর কৃতিত্ব: [web/public/ASSETS_ATTRIBUTION.md](./web/public/ASSETS_ATTRIBUTION.md)

## Developer

**Zobayer** — Founder & Developer
- WhatsApp: 01611649753
- Email: zobayerbt2026@gmail.com
- Facebook: https://facebook.com/61596358304735
- Sherwood International Private School and College, HSC Science
- Sherpur, Bogura

নিজের version-এ যা বদলানো হয়েছে: নাম **Open Fight**, applicationId `com.openfight.ar`, HTTPS/WSS-only network (plain HTTP বন্ধ), rotation-vector/gyroscope না থাকলে accelerometer + compass fallback aiming, Bengali upgrade guide (এই file)।

## Feature

- **২৩টা বন্দুক** — pistol, SMG, assault rifle, DMR, sniper, shotgun, LMG, launcher; AUTO / BURST / SEMI / BOLT / PUMP / LAUNCHER fire mode
- **9-slot Gunsmith** — optics, muzzle, barrel, magazine, stock, grip, laser, perk; coin শুধু খেলে আয় হয়
- **Mode:** Free For All (সর্বোচ্চ ৪ জন), Teams 3v3 (সর্বোচ্চ ৬ জন), Solo drone wave + ১১টা boss
- **4-letter room code** দিয়ে বন্ধুরা join, Even Footing, Tag Card, Victory Podium
- **Gadget:** Flashbang, Pulse Grenade, Smoke Screen, Cooldown Device
- **Custom HUD** — FIRE / RELOAD / AIM বোতাম নিজের মতো সাজানো যায়
- **Safety guard:** speed lock, low-light guard; camera video ফোনের বাইরে যায় না (on-device ML Kit pose detection)
- **Web PWA + native Android**, multiplayer Cloudflare Workers + Durable Objects দিয়ে

## নিজের মতো upgrade করা (Bengali guide)

সব game data এক জায়গায়: [`shared/game_spec.json`](./shared/game_spec.json) — Android ও web দুটোই এখান থেকে পড়ে।

| কী যোগ/বদল করতে চাও | কোথায় |
|---|---|
| নতুন বন্দুক / damage / fire rate | `game_spec.json` → `weapons` (আগের একটা weapon copy করে `id` বদলাও) |
| Gunsmith part | `game_spec.json` → `attachments`, slot তালিকা `attachmentSlots` |
| Skin | `game_spec.json` → `skins` |
| Gadget / throwable | `game_spec.json` → `throwables` |
| Solo drone / boss | `game_spec.json` → `soloDrones`, `soloBosses` |
| HP, speed lock, নিয়ম | `game_spec.json` → `rules` |
| Android UI / screen | `android/app/src/main/java/com/openlightwars/ar/ui/` |
| Web UI | `web/src/` |
| Multiplayer server | `cloudflare/src/index.ts` (অথবা local Rust server `server/`) |

নিয়ম:
1. `game_spec.json` বদলালে উপরের `version` সংখ্যাটা বাড়িয়ে দাও, যাতে client নতুন spec বুঝতে পারে।
2. নতুন weapon-এর `id` অবশ্যই unique হবে; 3D model না থাকলে আগের model-এর নামই রাখো, game ভাঙবে না।
3. Code বদলে GitHub-এ push করলেই Actions workflow (`.github/workflows/ci-release.yml`) web build, worker typecheck, Android unit test ও APK build করে artifact হিসেবে দেবে।
4. Version bump: tag দিলে (`v1.1.0` ইত্যাদি) ওই version নামেই APK ও GitHub Release তৈরি হবে। Tag ছাড়া build-এ version হবে `1.0.<run number>`। Local build-এ `ANDROID_VERSION_NAME` / `ANDROID_VERSION_CODE` environment variable দিয়েও বদলানো যায়।

## Android APK build

```bash
cd android
./gradlew testDebugUnitTest assembleRelease
# APK: android/app/build/outputs/apk/release/app-release.apk
```

Signing key না দিলে debug signing দিয়ে build হবে (নিজের ফোনে test-এর জন্য ঠিক আছে)। নিজের release key থাকলে environment variable দাও: `ANDROID_KEYSTORE_PATH`, `ANDROID_KEYSTORE_PASSWORD`, `ANDROID_KEY_ALIAS`, `ANDROID_KEY_PASSWORD` — key বা password কখনো repo-তে commit করবে না, GitHub Secrets-এ রাখবে।

## Web build

```bash
cd web
npm ci
npm run build
```

## Multiplayer server (Cloudflare) — প্রস্তুতি

এখনো নিজের Cloudflare-এ deploy করা হয়নি। করতে হলে:
1. `cloudflare/wrangler.toml`-এ Worker নাম ঠিক আছে কিনা দেখো (এখন `open-fight-ar`)।
2. Web build করে `cd cloudflare && npm ci && npx wrangler deploy` — free tier, card লাগে না। Login/token নিজে বসাবে, repo-তে রাখবে না।
3. Deploy-এর পর পাওয়া `https://open-fight-ar.<তোমার-subdomain>.workers.dev` URL-টা Android-এ default করতে `android/.../model/ProfileStore.kt`-এর `serverUrl` বদলাও, অথবা app-এর Settings → Multiplayer Server URL-এ বসাও (rebuild লাগবে না)। শুধু `https://` URL চলবে।

ততদিন app-এর default server upstream demo server — নিজের server বসালে player data তোমার নিজের কাছেই থাকবে।

## নিরাপত্তা

- শুধু private জায়গায় খেলো (নিজের ঘর/বন্ধ উঠান), public জায়গায় নয়। হাঁটা/দৌড় নয় — জায়গায় দাঁড়িয়ে ঘুরে নিশানা করো।
- Permission শুধু CAMERA, INTERNET, VIBRATE। Camera ছবি server-এ পাঠানো হয় না।

## License

MIT — মূল copyright ও attribution উপরে ও [LICENSE](./LICENSE) file-এ আছে।

## Auto-update (নিজে নিজে update)

App খুললেই GitHub Releases-এ নতুন version আছে কিনা check করে। নতুন version থাকলে popup আসবে — **Update করো** চাপলে APK download হয়ে Android-এর install screen খুলবে, সেখানে **Install** চাপলেই update শেষ। Android-এর নিয়মে পুরোপুরি নীরব (tap ছাড়া) install সম্ভব নয়, তাই শেষ Install tap-টা user-কেই দিতে হবে।

Update পাঠানোর নিয়ম:
1. Code বদলে `main` branch-এ push করলেই Actions APK build করে GitHub Release-এ তুলে দেবে, version হবে `1.0.<run number>` — আগের চেয়ে বড়, তাই সবার app-এ update popup আসবে।
2. বড় release-এ নিজে version দিতে চাইলে tag দাও, যেমন `v1.1.0`, তারপর `v1.2.0` — প্রতিবার আগের চেয়ে বড় সংখ্যা হতে হবে, নাহলে app update ধরবে না।
3. **একই signing key সবসময় রাখতে হবে।** Key বদলালে Android update install করতে দেবে না (আগের app uninstall করে নতুন করে বসাতে হবে)। তাই release keystore GitHub Secrets-এ রাখো: `ANDROID_KEYSTORE_BASE64`, `ANDROID_KEYSTORE_PASSWORD`, `ANDROID_KEY_ALIAS`, `ANDROID_KEY_PASSWORD`। Secret না থাকলে Actions debug key দিয়ে build করবে এবং warning দেবে — সেই APK update হিসেবে বসবে না।
4. Auto-update check login ছাড়া হয়, তাই repository/release **public** হতে হবে। Private repo হলে app নতুন version দেখতে পাবে না।
