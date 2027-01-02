# Security policy

## Supported version

Only the latest release is supported. Luna is a 0.x preview, and fixes are not backported to older versions.

## Reporting a vulnerability

Report it privately through [GitHub security advisories](https://github.com/capitalisming/Luna/security/advisories/new), or choose **Report a vulnerability** on the repository's Security tab. Please do not describe the problem in a public issue.

If that page is not available to you, open a bug report saying only that you have a security report. Leave out the details.

Include:

- the Luna version and Windows build
- the steps to reproduce it, in the simulator if possible
- what an attacker gains
- the headset model and firmware, if one is involved

Remove serial numbers, device paths and instance IDs. Do not test on a headset you do not own, and do not send unknown reports to a device to prove a point. A description is enough.

There is no guaranteed response time and no bounty.

## In scope

- Luna changing a headset setting without an explicit user action, on unverified firmware, or on the wrong device
- a way around the command allowlist, value limits or readback in the MOONDROP backend
- a device reply or an imported profile file that crashes Luna, runs code or leads to an unsafe write
- serial numbers, device paths or packets ending up in logs or exported files, including diagnostic reports
- Device Inspector sending anything to a device, or a report leaving the PC without the user
- Luna connecting to the network or asking for administrator rights, which it should never do
- a problem in the published package, including an outdated bundled .NET runtime with a known vulnerability

## Out of scope

- headset or receiver firmware, the radio link and MOONDROP Hub. Report these to MOONDROP. Luna is an independent project.
- vulnerabilities in Windows or .NET itself. Report these to Microsoft.
- attacks that need administrator rights or control of the user's Windows account
- the preview package being unsigned, which is [documented](docs/PACKAGING.md)

For ordinary bugs and requests for new devices, use the [issue forms](https://github.com/capitalisming/Luna/issues/new/choose).
