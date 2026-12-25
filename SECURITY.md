# Security and trust

Report sensitive issues through GitHub's **Security → Report a vulnerability** option if enabled. Otherwise open an issue requesting a private contact without sharing sensitive details.

- Only build trusted projects. Unity editor code, third-party build hooks, Xcode build phases and CocoaPods scripts can execute commands on their respective machines. Review them before enabling credentials.
- Use a dedicated private delivery repository with limited access, protected branches and environment approvals. A person able to change the receiver or workflow could access game assets and signing material.
- Keep all app keys out of the public package and the game repository. The editor checks for some common sensitive filenames and links in Xcode exports. It cannot guarantee detection of embedded or renamed secrets.
- The editor reads a token on demand. Prefer the narrowest permissions available. If a credential is exposed, revoke it through its issuer, replace it and audit recent workflow runs.
- Remote delivery uses a temporary private draft. A successful verified download consumes it, even if signing later fails. If a run is cancelled, review Releases for remaining publisher drafts before retrying.
- Only run the supplied receiver on fresh GitHub-hosted runners. The workflow temporarily installs certificates on macOS and removes the temporary keychain and input files when possible.
- Android upload may make the app available to internal testers. iOS tester availability depends on App Store Connect settings. The package has no production release mode.
