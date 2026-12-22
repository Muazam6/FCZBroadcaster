# Microsoft Store — First-Time Publishing Guide (FCZ Broadcaster v2.0.0)

This guide is for your **first** Microsoft Store submission. Your Inno Setup `.exe` installer is for **direct download only**. The Store requires **MSIX** format — we added `store-packaging/` for that.

---

## Overview (big picture)

```
1. Create developer account (free)
2. Reserve app name in Partner Center
3. Build MSIX package (.msixupload)
4. Fill Store listing (text, screenshots, privacy URL)
5. Upload package + submit for certification
6. Microsoft reviews (1–3 business days typical)
7. App goes live in Microsoft Store
```

**Good news:** You do **not** need a paid code-signing certificate for Store. Microsoft re-signs your MSIX after approval.

**No Visual Studio?** You do **not** need it. Use `build_store_msix_no_vs.ps1` (dotnet + small SDK download) or **free GitHub cloud build** — see [Part 3B](#part-3b--build-msix-without-visual-studio-low-disk-space).

---

## Part 1 — Developer account (one-time)

1. Go to **[Microsoft Store developer registration](https://storedeveloper.microsoft.com/)**  
   (New indie portal — not the old partner.microsoft.com for new accounts.)

2. Sign in with a **Microsoft account** (create one if needed).

3. Complete registration:
   - Account type: **Individual** (or Company if FCZ Chatroom is a registered business)
   - Pay the **one-time registration fee** (varies by country; often around $19 USD equivalent)
   - Verify identity (may take 24–48 hours)

4. When approved, you land in **Partner Center** / Store dashboard.

---

## Part 2 — Reserve your app name

1. In Partner Center → **Apps and games** → **New product** → **MSIX or PWA app**.

2. **Reserve name:** e.g. `FCZ Broadcaster`  
   - Name must be unique on the Store  
   - This holds the name while you prepare the package

3. Note your **Package Identity** after association (Visual Studio fills this in later):
   - Example pattern: `FCZChatroom.FCZBroadcaster`

---

## Part 3B — Build MSIX without Visual Studio (low disk space)

Visual Studio is **optional**. Pick **one** method:

### Method A — On your PC (needs ~2 GB free for publish + SDK cache)

```powershell
cd D:\PROJECTS\FCZBroadcasterV2\FCZBroadcaster\FCZBroadcaster\store-packaging
.\build_store_msix_no_vs.ps1
```

Output: `output\FCZBroadcaster_v2.0.0_x64.msix` — upload to Partner Center.

Uses **dotnet** (already installed) + downloads **Microsoft.Windows.SDK.BuildTools** NuGet (~200 MB), not full Visual Studio.

### Method B — GitHub cloud build (0 GB on your PC) **recommended if no space**

1. Push project to **GitHub** (free private repo is fine).
2. On GitHub → **Actions** → **Build Store MSIX (no Visual Studio)** → **Run workflow**.
3. When finished, download the **`.msix`** artifact from the run.
4. Upload that file to Partner Center.

Workflow file: `.github/workflows/build-store-msix.yml`

### Method C — MSIX Packaging Tool (small app from Microsoft Store)

Install **MSIX Packaging Tool** from Microsoft Store (~small app). Use “Application package” → point to your published `FCZBroadcaster.exe` folder. Good if scripts fail.

### Partner Center identity (without Visual Studio Associate)

After reserving your app name:

1. Partner Center → your app → **Product identity**
2. Copy **Package name** and **Publisher ID** (looks like `CN=...`)
3. Paste into `store-packaging/partner-identity.json`
4. Re-run `build_store_msix_no_vs.ps1`

---

## Part 3 — Install Visual Studio packaging tools (optional)

On the PC where you build:

1. Install **Visual Studio 2022** (Community is fine).

2. Workloads required:
   - **.NET desktop development**
   - **MSIX Packaging Tools** (or “Windows application packaging”)

3. Open solution:
   ```
   D:\PROJECTS\FCZBroadcasterV2\FCZBroadcaster\FCZBroadcaster.sln
   ```

4. You should see project: **FCZBroadcaster.Package** (under `store-packaging`).

---

## Part 4 — Associate app with the Store

**Do this once** after reserving the name:

1. In Visual Studio, right-click **FCZBroadcaster.Package**
2. **Publish** → **Associate App with the Store…**
3. Sign in with your developer account
4. Select the reserved app name (**FCZ Broadcaster**)
5. Visual Studio updates `Package.appxmanifest` with correct **Publisher** and **Identity**

> Without this step, upload to Partner Center will fail with publisher/identity mismatch.

---

## Part 5 — Build the Store package

### Option A — Visual Studio (recommended for first time)

1. Right-click **FCZBroadcaster.Package**
2. **Publish** → **Create App Packages…**
3. Choose **Microsoft Store** (NOT “Sideloading”)
4. Select **x64** architecture
5. Version: **2.0.0.0** (must match manifest; increment for each Store update)
6. Finish → you get a **`.msixupload`** file

### Option B — Script

```powershell
cd D:\PROJECTS\FCZBroadcasterV2\FCZBroadcaster\FCZBroadcaster\store-packaging
.\build_store_assets.ps1      # logos (first time)
.\build_store_package.ps1     # needs VS MSBuild + packaging workload
```

Upload the **`.msixupload`** file to Partner Center (not the raw `.exe` installer).

---

## Part 6 — Store listing (Partner Center)

Open your app → **Start submission** and complete each section:

### Required information

| Field | Suggested content for FCZ Broadcaster |
|--------|--------------------------------------|
| **Description** | Professional desktop radio broadcaster for FriendChatZone. Stream to Icecast/Shoutcast, dual decks, playlist, Caller Show browser capture, recording, and play history. |
| **Short description** | Professional radio broadcasting & streaming for FriendChatZone. |
| **Category** | Music & audio / Productivity (pick closest fit) |
| **Privacy policy URL** | **Required** — public HTTPS page (see `store-packaging/PRIVACY_POLICY_TEMPLATE.md`) |
| **Support contact** | friendchatzone@outlook.com |
| **Website** | https://www.friendchatzone.com |
| **Screenshots** | At least 1 (1920×1080 recommended): main UI, streaming, playlist |
| **Store logos** | 300×300 and other sizes — Partner Center will prompt |

### Capabilities you must explain (certification notes)

Your app declares:

- **`runFullTrust`** — Required for desktop WPF + microphone + WebView2 + NAudio.  
  **Certification note example:**  
  *“FCZ Broadcaster is a full-trust desktop broadcasting application. It requires direct access to audio devices (microphone, system loopback), local file playback, and WebView2 for chatroom integration. These cannot run in a sandboxed UWP container.”*

- **`microphone`** — For live voice broadcast.  
  **Note:** *“Microphone is used only when the user starts streaming or recording.”*

---

## Part 7 — Test before submit

1. **Install locally** (sideload test):
   - Create App Packages → Sideloading → install generated `.msix` on your PC
   - Test: stream, mic, decks, WebView2 chatroom, settings persistence

2. **Windows App Certification Kit (WACK)** — optional but helpful:
   - Run from Visual Studio or Start Menu
   - Test your `.msix` package

3. Checklist:
   - [ ] App opens without crash
   - [ ] Microphone permission prompt works
   - [ ] Streaming connects
   - [ ] Settings save to `%LocalAppData%\FCZBroadcaster\`
   - [ ] No test/debug URLs left in production build

---

## Part 8 — Submit for certification

1. Partner Center → your app → **Packages** → upload **`.msixupload`**
2. Complete all submission sections (pricing, markets, age rating, etc.)
3. **Pricing:** Free or Paid (your choice)
4. **Markets:** Select countries (e.g. Pakistan, US, UK, etc.)
5. **Age rating:** Complete IARC questionnaire (likely 12+ or Everyone — no mature content in app itself)
6. Click **Submit for certification**

**Timeline:** Usually 1–3 business days. You’ll get email if issues are found.

---

## Part 9 — After approval

- App appears in Microsoft Store search
- **Updates:** Bump version in `FCZBroadcaster.csproj`, `Package.appxmanifest` (`2.0.1.0` format), build new `.msixupload`, submit new submission
- You can **keep** the Inno Setup `.exe` for users who download from your website — Store and direct installer can coexist

---

## Common first-time mistakes (avoid these)

| Mistake | Fix |
|---------|-----|
| Uploading `.exe` installer | Store needs **MSIX / .msixupload** only |
| Choosing “Sideloading” in VS | Choose **Microsoft Store** for upload file |
| No privacy policy URL | Publish a page on friendchatzone.com |
| Skipping “Associate with Store” | Publisher identity won’t match |
| `requireAdministrator` in manifest | Your app uses `asInvoker` — good for Store |
| Package too large | Self-contained ~150 MB is OK; Store allows large desktop apps |

---

## Files in this repo for Store

```
FCZBroadcaster/store-packaging/
  FCZBroadcaster.Package.wapproj   ← MSIX packaging project
  Package.appxmanifest             ← capabilities, version, identity
  Images/                          ← Store logos (generate with build_store_assets.ps1)
  build_store_package.ps1          ← build script
  build_store_assets.ps1           ← logo generator
  PRIVACY_POLICY_TEMPLATE.md       ← copy to your website
```

---

## Need help?

- [Publish your first Windows app (Microsoft)](https://learn.microsoft.com/en-us/windows/apps/package-and-deploy/publish-first-app)
- [MSIX desktop packaging](https://learn.microsoft.com/en-us/windows/msix/desktop/desktop-to-uwp-packaging-dot-net)
- [Create MSIX app submission](https://learn.microsoft.com/en-us/windows/apps/publish/publish-your-app/msix/create-app-submission)

---

**Your next step:** Register at [storedeveloper.microsoft.com](https://storedeveloper.microsoft.com/), reserve **FCZ Broadcaster**, then open the solution in Visual Studio and **Associate App with the Store**.
