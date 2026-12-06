The packed samples of every released Jourfin, as that release committed them in `samples/`. They never change: a test
(`CompatibilityTests`) opens each with the current code, validates it and saves it again, so a file made by an older
release keeps opening. Each release adds its own folder in its release pull request (docs/RELEASES.md).

- `0.1.0/`: format 1.0, `minimal.jourfin` and `unknown-extensions.jourfin`.
- `0.2.0/`: format 1.1, `minimal.jourfin` and `unknown-extensions.jourfin`.
