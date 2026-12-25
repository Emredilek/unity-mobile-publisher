# Contributing

Start with a small reproducible case. Useful reports include the Unity patch version, platform, host OS, failing stage and a redacted error. Keep game code, exports, keystores, profiles, tokens and account identifiers private. For a sensitive issue follow [SECURITY.md](SECURITY.md).

## Local development

Open the package from disk in an existing Unity 6 project with **Package Manager → Install package from disk** and select the root `package.json`. The editor assembly should compile without player dependencies. Test only the affected path. Use a dedicated test app for store work.

Before a pull request, run the relevant checks from the [README](README.md#development). Pure C# tests use an HTTP fixture and a test adapter for Unity JSON. Python tests generate a temporary JDK signing fixture. They do not need an Apple or Google account. Keep the private workflow and Editor dispatch fields in sync and add a regression test for each new input or failure path.

Explain how to reproduce the original issue, what changed, what you tested and what still needs device or store validation. Never attach export archives or private workflow logs. Changes to a remote destination must keep explicit confirmation, private repository checks and test-only delivery.
