# Local test builds

After each completed improvement, build and deliver a runnable local Beta. Use the base version from Version.txt and increment the Beta sequence from the most recently delivered local build for that base, starting at 1. Reuse Build/Release/QuickLook-Next.exe and its runtime files for every local Beta.

Set QL_BUILD_VERSION to <base>-Beta-<number> and run Scripts/update-version.ps1 and build.ps1. Verify the compiled product version and include a link to the executable in the handoff. Keep Version.txt at the stable base version.

Close a running QuickLook-Next instance when it blocks replacing the local build or running the new Beta. After verifying the build, launch its executable and leave it running for the user's test.
