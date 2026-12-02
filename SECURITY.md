# Security policy

Is It Cooked? runs with administrator rights when you allow it, reads crash dumps and event logs, and can download and start the PawnIO driver installer. Security reports are taken seriously.

## Supported versions

Only the latest release gets fixes. Please update before reporting.

## Reporting a vulnerability

Please **don't open a public issue** for security problems. Instead, use GitHub's private reporting: open the repository's **Security** tab and click **Report a vulnerability**. Include:

- what an attacker could do, and how (steps or a proof of concept)
- the app version and Windows version

You'll get a reply as soon as possible. A fix is released first, then the problem is disclosed.

## What the app does and doesn't do

- No telemetry or analytics, and no accounts. Nothing about your PC is sent anywhere.
- It uses the network for one thing only: when you ask for the sensor driver, it downloads `PawnIO_setup.exe` from PawnIO's official GitHub releases. It runs the file only if its Authenticode signature is valid and was issued to PawnIO's author (see [`src/PawnIo.cs`](src/PawnIo.cs)).
- It never changes Windows settings on its own. Fixes are explained, and you apply them.
