# Hello Autofill

A Windows 11 desktop prototype for multiple named logins. A global Ctrl+Alt+Shift+letter or digit shortcut selects a Windows login by executable name and exact, case-sensitive window title, or selects a website login by its Chrome origin. Login secrets are stored separately in Windows Credential Manager; entry names and matching settings are stored in `%LOCALAPPDATA%\HelloAutofill\entries.json`.

1. Open the app and select **New**. Enter a descriptive name, the executable filename (for example `javaw.exe`), exact window title, username, and password. In **Options**, set the global shortcut. Select **Save**. If the shortcut is unavailable, choose another key or close the conflicting program.
2. Focus the first enabled field in the specified desktop app. Press the global shortcut and complete Windows Hello. For an app that loses field focus during verification, enable **Switch away and back after Windows Hello** in that login entry and keep another window open for the switch. The app types only if the original field is focused again. With both fields enabled, the app types the username, presses Tab, types the password, then presses Enter. With only one field enabled, it types into the focused field and presses Enter.
3. Test first with disposable credentials and verify that Tab moves to the correct password field. A login form may have a different tab order, and this prototype cannot reliably identify the password field in every app. If Tab moves to another field, the password can be typed there. Use this feature only after verifying the form's tab order.

Select **Fill username**, **Fill password**, or both for each Windows or website login. Enter only the enabled credentials. Edit an entry by selecting it, changing its settings, and re-entering all enabled credentials; save. Delete removes the credential and entry. Keep the app open to use shortcuts. Window titles must match exactly and may change. Executable names and titles can be spoofed, so these checks are a guard against accidents, not a strong application identity check. Common browsers are blocked as Windows app targets. Use a Website entry with the Chrome integration described below.

The prior single-login credential, `HelloAutofill/Default`, is left untouched in Windows Credential Manager and is not migrated or displayed; create new entries manually. You can remove the old entry using Windows Credential Manager after confirming the new one works.

Build using .NET 8 SDK and `dotnet build`. This machine has an isolated SDK at `%LOCALAPPDATA%\HelloAutofillDotnet\dotnet.exe`. Windows 11 build 22000 or later and configured Windows Hello are required. The initial restore may need `dotnet restore --source https://api.nuget.org/v3/index.json`.

Windows Hello gates filling through this app; it does not cryptographically bind access to saved secrets. Other processes running as the same Windows user may be able to read them, and malware can observe simulated input. Focus checks cannot eliminate all races. This is not a security-reviewed password manager.

## Window picker and tray

Select **Refresh windows**, then choose an open window to populate its executable and exact title. Some protected or elevated windows may not appear. Check the values before saving; window titles can change. Minimize to keep the app and its shortcuts running in the notification area. Double-click the tray icon or choose **Open** from its menu to restore the window; choose **Exit** to stop it. Closing the main window also hides it to the tray. Use the tray menu’s **Exit** command to quit.

## Options

Use **Options** to enable or disable startup when you sign in to Windows. Startup launches the app in the system tray; use the tray icon to open it. The setting applies only to your Windows account and points to the currently running executable; update the setting if you move or replace that executable. If startup was enabled in an older version, disable and re-enable it to update the command.

## About and updates

**About** appears on first launch for each Windows user and shows the app version, security limitations, a manual update check, and a link to GitHub releases. The app checks the public GitHub latest-release API on startup and every 12 hours while running, and shows a tray notification when it finds a newer version. Checks send an unauthenticated request to GitHub. A failed check does not mean the app is up to date. The user downloads and replaces the executable manually; no automatic code execution or binary replacement is performed.

To publish a future release, set the project version to a three-part version (for example, `0.1.2`), commit and push it, then push the matching tag (for example, `v0.1.2`). GitHub Actions builds a self-contained Windows x64 executable and SHA-256 checksum and creates a draft release. Review and publish the draft on GitHub to make it available to the updater. The executable is not code-signed; the checksum checks integrity but does not establish publisher identity. Close the running app before replacing its executable, and update the Windows startup setting if the executable path changes.

## Chrome website logins

Website entries use the accompanying Chrome extension and native host. In a standalone release, open **Options**, select **Install Chrome extension**, and approve installation and permissions in Chrome. The app registers its bundled native host for your Windows account. Restart Chrome if the shortcut connection does not start.

For development or manual installation, in Chrome open `chrome://extensions`, enable Developer mode, choose **Load unpacked**, and select the `chrome-extension` folder in this repository. Copy the extension ID displayed on that page. In PowerShell, from the repository folder run `./install-chrome-host.ps1 -ExtensionId YOUR_EXTENSION_ID` (replace the placeholder). This builds and registers the host for the current Windows user and that exact extension ID. Reload Chrome or the extension if needed. Repeat registration if the extension ID changes. When run from a source checkout, the script requires the .NET 8 SDK and downloads the Windows runtime packs when publishing. The Chrome release archive includes a prebuilt host and does not require the SDK.

In Hello Autofill choose **Website (Chrome)** and save the exact origin, e.g. `http://192.168.1.10:8080`, plus the login credentials. Open that site in Chrome and click the Hello Autofill toolbar icon; complete Windows Hello. The extension fills the enabled fields in the top-level page, requiring a single unambiguous match for each enabled field. When the website entry?s **Submit login after filling** option is enabled, it activates the default submit button or requests form submission if there is no submit button. Disable it to fill without submitting. Existing website entries default to enabled. If it cannot identify a suitable form, it fills the fields and asks you to submit manually. It rejects ambiguous forms and forms targeting a different origin. It may not work with multi-step forms, iframes, shadow DOM, or unusual controls. The extension and host do not need the main app to remain open.

HTTP sends credentials without network encryption, and bypassing an HTTPS certificate warning does not authenticate the server. Exact-origin matching cannot stop a network attacker or a compromised site from capturing a credential. Prefer valid HTTPS; use only sites and networks you trust. Other processes running as the same Windows user may access Credential Manager, extension data, or native-host messages; Windows Hello does not cryptographically protect these credentials.

### Global shortcut

In **Options**, enter a letter or digit under **Global autofill shortcut** and select **Save**. With the app running (including in the tray), focus a Windows login field or Chrome login page and press Ctrl+Alt+Shift plus that key. Windows entries are matched by executable and exact title; if multiple entries match, no credentials are filled until the duplicate is resolved. Clear the field and save to disable the shortcut. Windows Hello and the same origin and form checks still apply. A shortcut already used by another app or a development option cannot be saved. Previous per-entry shortcuts no longer activate logins; the existing Chrome shortcut setting becomes the global shortcut.

The extension now requests access to HTTP and HTTPS pages and Chrome tab information so it can act on the focused tab after the Windows shortcut. It uses that access only when you invoke autofill. If upgrading from an earlier build, quit Chrome completely, rerun `install-chrome-host.ps1` with your extension ID to update the native host, then start Chrome and reload or re-enable the extension at `chrome://extensions`, accepting the new permissions. The shortcut requires the updated host and extension; the toolbar button continues to be available.

### Updating the Chrome native host

Release builds include the matching native host. When the desktop app starts, it checks an existing per-user Hello Autofill Chrome host registration and updates it from the bundled host if needed; no host is downloaded. You can also select **Options ? Update Chrome host** to check manually. After an update, restart Chrome so its persistent shortcut connection uses the updated host. The existing registered extension ID is preserved. This updates an existing registration only; first-time installation still requires the setup steps above. Development builds without a bundled host report that no host is included. Updating the desktop app itself remains a manual download and replacement.

Website single-field entries require an extension and native host that support field selection. Older extensions are rejected for single-field logins and logins with submission disabled, since they cannot honor those settings.
