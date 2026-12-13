# Local test builds

Handle routine, reversible fixes and verification autonomously. Complete the entire version phase before building and launching one consolidated local Beta. Reserve subsequent Betas for feedback fixes. Use the target version from the current development phase and increment the Beta sequence from the most recently delivered local build for that target, starting at 1. Check local Git tags and the executable version before numbering. Reuse Build/Release/QuickLook-Next.exe and its runtime files for every local Beta.

Set QL_BUILD_VERSION to <target>-Beta-<number> and run Scripts/update-version.ps1 and build.ps1. Run the Release test suite and verify the compiled product version. Keep Version.txt at the last stable release.

Save each verified Beta as a local Git commit of the relevant changes and a lightweight local/<target>-Beta-<number> tag. Keep unrelated work out of the commit. Only package and publish a release when explicitly requested. Push only the intended branch and release tag. For rollback, preserve pending work and rebuild the last user-confirmed checkpoint or stable release from an isolated checkout. Avoid destructive resets.

Close a running QuickLook-Next instance when it blocks replacing the local build or running the new Beta. After verifying the build, launch its executable and leave it running for the user's test.

Report the version, executable link, changes, verification results, rollback point, and a short manual test guide with expected behavior.
