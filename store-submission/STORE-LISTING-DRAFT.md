# Chrome Web Store listing draft

Review all statements against the final product and your actual data practices before submitting. This is a draft, not a guarantee of policy compliance.

## Name
Hello Autofill

## Short description
Fill an explicitly saved website login after Windows Hello.

## Detailed description
Hello Autofill is a companion extension for the Hello Autofill Windows desktop app. It helps you fill a saved website login in Chrome after you explicitly request it and complete Windows Hello.

Set up a website entry in the Windows app with the exact website origin, username, and password. Open the site in Chrome, then click the extension button or use the shortcut configured in the Windows app. The extension checks the active page and asks the local Windows host to verify your identity. It fills a matching login form and attempts to submit it.

The Windows desktop app and its native messaging host must be installed separately. Windows 11 and configured Windows Hello are required. The shortcut requires the Windows app to be running. Some sites, including those with multi-step forms, iframes, shadow DOM, or unusual controls, may not work.

Windows Hello gates filling through the companion app. This project has not undergone a security review.

## Single purpose
Help the user fill a previously saved website login in Chrome after explicit activation and Windows Hello verification via the companion Windows application.

## Permissions ? draft justifications
- scripting: Inspect the active page for a supported login form and fill it after verification.
- nativeMessaging: Communicate with the locally registered Windows native host for shortcut events, Windows Hello, and retrieving the matching saved credentials.
- notifications: Report whether filling or submission was attempted and show errors.
- HTTP and HTTPS host access: Allow the Windows-triggered shortcut to inspect and fill the explicitly selected website. The current implementation requests all HTTP and HTTPS sites; assess whether per-origin optional permissions can provide the same feature with narrower access before submitting.

## Privacy practices ? facts to verify and disclose
- The extension handles authentication information (usernames and passwords), website origins/URLs, and login form data. Review the dashboard's categories and select all that actually apply.
- It receives the matching credential from the native host, inserts it into the selected page, and requests form submission. The destination site receives information according to that site's form behavior.
- The Windows app stores credentials in Windows Credential Manager and entry settings in the current user's local application data folder.
- The app makes unauthenticated requests to GitHub's releases API at startup and approximately every 12 hours while running to check for updates. GitHub receives the network request and associated network metadata.
- No account-wide collection, analytics, advertising, sale, or developer-operated credential server is implemented in the reviewed source. Recheck this before certifying anything in the dashboard.
- Review whether the product needs an in-product prominent disclosure and affirmative consent in addition to the linked privacy policy. The current extension has no dedicated first-run disclosure.

## Reviewer's setup notes
1. Install the Windows 11 Hello Autofill companion app and configure Windows Hello.
2. Register the native messaging host for the extension ID assigned by Chrome Web Store. The release archive includes the host and installer; the current installer accepts an extension ID.
3. Use a test-only login site and disposable credentials; save its exact origin in the desktop app. The extension only fills a matching origin.
4. Click the extension icon, complete Windows Hello, and observe the form. Do not supply real account credentials.
5. For the shortcut, set a key in Options, keep the desktop app running, focus Chrome, and press Ctrl+Alt+Shift plus the key.

## Outstanding items before submission
- Publish the privacy policy at a public URL after replacing the contact placeholder and verifying all statements.
- Review screenshot-1280x800.png: saved entry names, the outdated instructional text, and the update notice were covered for privacy and accuracy. Replace it with a fresh screenshot of the current version if Google requires an unaltered product screenshot.
- Review the supplied promotional tile and icon against the current Chrome Web Store image rules.
- Assess the extension's HTTP credential submission and certificate-warning behavior against Google's secure handling requirements. Google says not to transmit user data over HTTP; approval is not assured. Don't certify compliance until the behavior and policy have been reviewed.
- Evaluate minimum permissions, user-facing disclosure/consent, companion-app packaging and review instructions. Review and security test before public distribution.
- After upload, use the assigned Web Store ID to register the host; it may differ from the unpacked extension ID. Automated installation in the desktop app is not implemented yet.
