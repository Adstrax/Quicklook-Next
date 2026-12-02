# Local test builds

After each completed improvement, build and deliver a runnable local Beta. Use the base version from Version.txt and the next unused positive sequence number for that base, starting at 1. Keep prior builds under Build/Beta/V<base>-Beta-<number>.

Set QL_BUILD_VERSION to <base>-Beta-<number>, run Scripts/update-version.ps1 and build.ps1, and stage the complete runtime in the versioned Beta folder. Verify the compiled product version and include a link to the executable in the handoff. Keep Version.txt at the stable base version.
