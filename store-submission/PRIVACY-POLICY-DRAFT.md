# Hello Autofill privacy policy ? draft

**Publisher:** Udara Dhananjaya
**Contact:** udaradhananjaya94@gmail.com
**Effective date:** 01/12/2026

This draft describes the currently reviewed Hello Autofill Chrome extension and Windows companion app. Verify it against the version you publish, replace all placeholders, and publish it at a public URL before linking it in the Chrome Web Store.

## Information handled

When you request autofill, the extension reads the active page's origin and inspects the page for a supported login form. It receives the matching username and password from the Windows native host after Windows Hello verification, inserts them into that page, and attempts to submit the form. The website and its operator can receive the information entered into the form. The extension also uses the active tab and window information needed to target the request and report status.

In the Windows app, website origins, entry names, and matching settings are stored on your device in the current user's local application data. Usernames and passwords are stored in Windows Credential Manager. You can delete saved entries in the Windows app. Windows Hello verifies use through this app; it does not cryptographically bind other processes on your Windows account from accessing saved secrets.

## Network connections and sharing

The extension communicates with the companion host on your device through Chrome native messaging. When the extension fills a login, the selected website can receive the credentials and other form data, and the site determines how it processes them. Connection security depends on the website and the browser connection. HTTP traffic is not encrypted, and certificate warnings indicate that the server's identity has not been verified.

The desktop app checks GitHub's public releases API at startup and periodically while running to check for updates. GitHub receives the request and associated network metadata, such as your IP address. GitHub processes such data under its own policies. The reviewed implementation does not send saved credentials to a developer-operated server or include advertising or analytics; verify this remains true for the published version.

## Retention and deletion

Saved entries remain on your device until you delete them in the app or remove the relevant local data and Windows credentials. Browser websites and GitHub may retain data according to their own policies. Removing the extension alone does not delete saved credentials.

## Security and limitations

Use valid HTTPS and trusted websites and networks. Other processes running under the same Windows account may be able to access credentials or observe input. This application has not been independently security-reviewed.

## Limited use and policy changes

Hello Autofill uses information accessed through Chrome only to provide its website autofill functionality. The extension does not sell user data or use it for advertising, credit decisions, or lending. User data is shared with the website selected by the user as needed to fill and submit the login form. Hello Autofill’s use of information received from Chrome APIs is intended to comply with the Chrome Web Store User Data Policy, including its Limited Use requirements.

We may update this policy to reflect changes to the product. The current policy will be available at [replace with public policy URL].

## Contact

udaradhananjaya94@gmail.com
