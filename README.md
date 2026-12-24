# AuxPulse

AuxPulse is a Dalamud plugin for FINAL FANTASY XIV that drives your own adult toys through [Intiface Central](https://intiface.com/central/). Chat lines, emotes and Slappy & Grabby actions can trigger vibration patterns, and a paired partner can control intensity through a remote window while you keep the limits.

**18+ only.** The plugin asks you to confirm you are an adult before it does anything.

Source: [github.com/auxee/AuxPulse](https://github.com/auxee/AuxPulse). Release zips: [Releases](https://github.com/auxee/AuxPulse/releases).

## Installation

1. Open Dalamud's settings by typing `/xlsettings` in chat.
2. Go to the *Experimental* tab.
3. Under *Custom Plugin Repositories*, add `https://raw.githubusercontent.com/auxee/AuxDalamudRepo/main/repo.json`.
4. Save and close.
5. Install **AuxPulse** from the plugin installer like any other plugin.

The same feed also has **AuxSlappy**, our Slappy & Grabby build with the action feed AuxPulse needs (see below).

## What it does

- Connects to Intiface Central over the Buttplug WebSocket protocol (default `ws://127.0.0.1:12345`) with the Buttplug C# client 5.1.1.
- Lists every toy output (vibrate, rotate, oscillate, constrict, linear stroke) and shows the live level of each.
- Runs one background loop (about 15 updates per second) that only sends a command when the level actually changes.
- Reconnects on its own with a growing wait of 5, 10, 20, then 30 seconds.
- Trigger rules for chat (keywords or regex, sender and channel filters), emotes (by emote, done by you or to you) and Slappy & Grabby actions, each with a pattern, a cooldown, a priority and the toys it should drive.
- Six patterns: Steady, Pulse, Wave, Escalate, Tease, Heartbeat.
- Test controls to try toys by hand.
- Partner remote screens for both sides: a pairing code, host approval, a live slider, patterns, hold-for-max, pause, takeover and a status line.

## Safety

- **Stop key**: Ctrl + Shift + End by default (you can change it in the Safety tab). It stops every toy, ends any remote session and locks hosting for the safeword cooldown. `/auxpulse stop` does the same. After a stop, nothing moves until you clear it.
- **Caps**: a global max strength, a per-toy max strength, and a separate max for your partner. The lowest one always wins, and it is enforced on your PC.
- **Ramp limit**: strength can only rise so fast; drops are instant.
- **Automatic stop** when you log out, during loading screens, when the game stops responding for 1.5 seconds, and when the connection to Intiface drops.
- **Partner signal timeout**: if your partner's signal stops for 300 to 500 ms (400 ms by default), their part drops to zero.

## Only one app can control your toys

Intiface Central accepts one client at a time. If you also use Slappy & Grabby with its Toys connection on, the two plugins will fight over the same toys. Turn Slappy & Grabby's Toys connection off before you connect AuxPulse. The Toys tab asks you to confirm this before the Connect button works.

## Commands

| Command | What it does |
| --- | --- |
| `/auxpulse` | Open or close the main window |
| `/auxpulse stop` | Stop everything (same as the stop key) |
| `/auxpulse reset` | Clear the stop so toys can move again |
| `/auxpulse pause` / `resume` | Pause or resume all output |
| `/auxpulse connect` / `disconnect` | Connect to or disconnect from Intiface Central |
| `/auxpulse remote` | Open the partner remote |
| `/auxpulse status` | Print the current state in chat |

## Building

You need the .NET 10 SDK and the Dalamud dev files (set `DALAMUD_HOME` if they are not in the default place).

```
dotnet build AuxPulse.sln -c Release
dotnet test AuxPulse.Tests -c Release
```

The plugin zip ends up in `AuxPulse/bin/x64/Release/AuxPulse/latest.zip`. To try it, add the folder with `AuxPulse.dll` as a dev plugin location in Dalamud.

## Partner remote relay

The relay lives in `relay/`. It is a small Bun + TypeScript server with no runtime dependencies. Both sides need the same `wss://` relay address (plain `ws://` is only accepted for a relay on the same PC, for testing).

How a session runs:

1. The host connects and sends `{"v":1,"type":"host","code":"ABC234",...}`. The relay keeps the code for 5 minutes. A code that is already waiting is refused.
2. The partner connects and sends `{"v":1,"type":"join","code":"ABC234","name":"..."}`. The relay pairs the two, passes the join to the host unchanged and drops the code, so a second join with it fails.
3. The host replies `joinPending`, then `approved` (with a session id) or `denied`. The relay holds back `control` and `status` until it has seen `approved`. After that it forwards every message unchanged: `status` from the host every 500 ms, `control` from the partner at least every 120 ms, `end` from either side and `safeword` from the host.
4. When either side drops, the relay sends the other side `end` with the session id and closes it.

Relay rules:

- Messages must be text, at most 4 KB, and match the version 1 shape. Unknown fields or types close the connection. The host may only send `joinPending`, `approved`, `denied`, `status`, `end`, `safeword`, `ping` and `pong`. The partner may only send `control`, `end`, `ping` and `pong`.
- The first message must arrive within 10 seconds. A join that is not approved within the code's 5 minutes is closed. An approved session with no messages for 60 seconds is closed, and every session ends after 250 minutes.
- Limits: 40 messages a second per connection (bursts of 80), 8 connections per address, 500 connections and 200 rooms in total, and 10 failed joins per address a minute. Browser pages are refused unless their origin is listed in `RELAY_ALLOWED_ORIGINS`.
- Nothing is stored. The relay does not log codes, names, messages or addresses. `GET /healthz` returns `{"ok":true,"rooms":0,"waiting":0,"connections":0}`.
- On SIGINT or SIGTERM it sends `end` ("Relay shutting down") to everyone, closes with 1001 and exits.

Every message carries a protocol version, a session id, a rising sequence number and a send time. The host ignores messages from another session and repeated or older sequence numbers, and keeps only the latest control state. The send time is only used to spot delays: the host learns the gap between the partner's clock and its own from the fastest message of the session and drops a message that arrives more than 5 seconds later than that. A partner whose clock is hours off still works. The partner also never sends control more often than every 50 ms.

### Running the relay

You need [Bun](https://bun.sh) 1.5 or newer.

```
cd relay
bun install
bun test
bun run typecheck
bun run start
```

Settings (environment variables):

| Variable | Default | What it does |
| --- | --- | --- |
| `RELAY_HOST` | `127.0.0.1` | Address to listen on |
| `RELAY_PORT` | `8787` | Port to listen on |
| `RELAY_TLS_CERT`, `RELAY_TLS_KEY` | (none) | Certificate and key files for direct `wss://` |
| `RELAY_TRUST_PROXY` | off | Behind a TLS proxy: take the address from the last `X-Forwarded-For` entry |
| `RELAY_ALLOWED_ORIGINS` | (none) | Comma-separated browser origins that may connect |
| `RELAY_CODE_TTL_SECONDS` | `300` | How long an unused code waits |
| `RELAY_IDLE_SECONDS` | `60` | Idle limit for an approved session |
| `RELAY_MAX_CONNECTIONS`, `RELAY_MAX_PER_IP`, `RELAY_MAX_ROOMS` | `500`, `8`, `200` | Limits |

Two ways to serve `wss://`:

- **Behind a proxy** (recommended): keep the relay on `127.0.0.1`, set `RELAY_TRUST_PROXY=1`, and let the proxy handle TLS. With Tailscale: `sudo tailscale serve --bg --https=443 http://127.0.0.1:8787` (devices on your tailnet only), or `sudo tailscale funnel --bg --https=443 http://127.0.0.1:8787` (public, needs Funnel turned on for the tailnet). The relay address is then `wss://<machine>.<tailnet>.ts.net/`.
- **Direct TLS**: set `RELAY_HOST`, `RELAY_PORT`, `RELAY_TLS_CERT` and `RELAY_TLS_KEY`.

`relay/auxpulse-relay.service` is a systemd unit for the proxy setup. Install it with `sudo cp relay/auxpulse-relay.service /etc/systemd/system/` and `sudo systemctl enable --now auxpulse-relay`.

### Testing with the plugin

1. Start the relay on the PC that runs the game (`bun run start`), or use one behind a `wss://` proxy.
2. Check `http://127.0.0.1:8787/healthz` (or `https://<address>/healthz`) shows `"ok":true`.
3. On the host: in the Remote tab set the relay to `ws://127.0.0.1:8787/` (or the `wss://` address) and press "Get a pairing code". Health now shows `"waiting":1`.
4. On the partner (a second game client, or a second PC with the `wss://` address): enter the code and join. The host sees the request; approve it. Health shows `"rooms":1,"waiting":0`.
5. Move the partner slider and check the host's toys follow, capped by the host's partner limit.
6. Check the stops: the host's stop key ends the session on both sides; closing either game or the relay (Ctrl+C) stops the toys within half a second; a second join with an old code is refused.

## Slappy & Grabby actions

The official Slappy & Grabby does not share its actions with other plugins yet, so with it the Triggers tab says the feed is not supported. [AuxSlappy](https://github.com/auxee/AuxSlappy) is our build of [Slappy & Grabby](https://github.com/CandyAppleUwU/SlappyGrabby) by CandyApple with the feed added. It reports slaps (`slap`, `start`), kisses (`kiss`, `start` when the kiss begins and `stop` when it ends) and DPS impacts (`dps`, `tick`), only when you are the one acting or the one acted on. Grabs, hugs, hands and leashes are not in the feed yet. A rule with the phase left on "Start or tick" fires on `start` and `tick` but not on `stop`.

To use it, turn off or uninstall the official Slappy & Grabby, then install AuxSlappy from the same feed. Only have one of the two loaded at a time. AuxSlappy keeps the `/slappy` commands and the `GrabbySlappy.*` IPC names, so the feed works the same with any Slappy build that adds it.

AuxPulse looks for an IPC function named `GrabbySlappy.Events.Poll` that takes the last sequence number it has seen and returns a JSON list of recent actions:

```json
{ "events": [ { "seq": 42, "time": 1735689600000, "kind": "slap", "phase": "start", "actor": "Name@World", "target": "Name@World", "zone": "..." } ] }
```

AuxPulse polls it four times a second, skips the history it finds on the first poll, and only reacts to actions done by you or to you.

## Known limits

- Not yet tested in game. Still to check by hand:
  - the emote hook signature on the current game version
  - chat triggers
  - a real Intiface Central with real toys, including a linear (stroke) toy
  - the stop key
  - the stops on loading screens and logout
- The partner remote and relay have not been tried in game yet.
- Buttplug 5.1.1 brings its own copy of Newtonsoft.Json. It has not been checked yet whether that clashes with the copy Dalamud loads.
