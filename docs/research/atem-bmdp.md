# Blackmagic ATEM over BMDP — what a read-only switcher client can rely on

Ticket: [#11](https://github.com/booth-scc/ShoresVid/issues/11) · Branch: `ticket/11-atem`
Author: implementation subagent · Date: 2026-12-09
Environment: Windows 11 livestream PC, .NET 10. No ATEM was reachable from this session.

**Status: no packet capture of the booth ATEM exists.** Every statement below is tagged with
where it came from. Anything that needs the real switcher is **OUTSTANDING**, with the exact
bytes or test to capture at the desk. No firmware or protocol version is asserted anywhere:
that number must be read from the device, never guessed.

Legend:

| Tag | Meaning |
| --- | --- |
| **MEASURED** | Observed on this network/PC in this session. |
| **VENDOR** | Stated by a Blackmagic Design document (source B-number in brackets). |
| **THIRD-PARTY** | Documented or implemented by an independent, widely used open-source ATEM project; corroboration only (S-number in brackets). |
| **INFERENCE** | My synthesis from the above; a hypothesis, not a document. |
| **OUTSTANDING** | Not resolvable without the booth ATEM; test specified in §8. |

**Clean room.** The C# implementation was written from the public descriptions below, not
copied from any third-party code. The sources were read for the wire layout, then the codec,
state machine and client were written fresh (ADR 0002). The one place a third-party
implementation is cited as behavioural evidence — LibAtem's constant bytes in `PrvI` — is a
data field, not code.

---

## 1. The short version

| Quantity | Value | Status | Source |
| --- | --- | --- | --- |
| Transport | UDP **9910** | THIRD-PARTY | S1, S2 |
| Packet header | 12 bytes: 5 flag bits + 11-bit length, session, acked id, retransmit request, reserved, packet id | THIRD-PARTY | S1, S3, S4 |
| Length field | total datagram size, including the 12-byte header | THIRD-PARTY | S1 |
| Flags | `AckRequest` 0x01, `NewSessionId` 0x02, `IsRetransmit` 0x04, `RetransmitRequest` 0x08, `AckReply` 0x10 | THIRD-PARTY | S1, S3 |
| Packet id | 15-bit (0–32767), wraps; only reliable packets advance it | THIRD-PARTY | S3, S4 |
| Command block | `u16` length (includes 8-byte header), 2 padding bytes, 4 ASCII name, data | THIRD-PARTY | S1, S4 |
| Handshake | SYN with 8-byte payload `01 00 00 00 00 00 00 00`; reply status `0x02` accepted, `0x04` restart | THIRD-PARTY | S1 |
| Session id | assigned by the switcher; the hello reply may echo the temporary id | THIRD-PARTY | S1, S4 |
| Program bus | `PrgI`, M/E index at byte 0, source `u16` BE at bytes 2–3 | THIRD-PARTY | S3, S4 |
| Preview bus | `PrvI`, index at byte 0, source at bytes 2–3, four vendor bytes after | THIRD-PARTY | S3, S4 |
| Transition position | `TrPs`, index at 0, `InTransition` bit 0 at 1, remaining frames at 2, handle at 4–5 | THIRD-PARTY | S3, S4 |
| End of initial dump | `InCm`; the dump closes with an empty reliable packet | THIRD-PARTY | S1, S4 |
| Client keepalive | empty reliable packet; the switcher answers with an ACK | THIRD-PARTY | S2, S4 |
| Switcher keepalive interval | **not measured**; clients are told 1–5 s of idle can drop a session | THIRD-PARTY | S2 |
| Real handshake bytes | **not captured** | OUTSTANDING | §8 |
| `PrvI` bytes 4–7 meaning | unknown; LibAtem writes a constant and marks it TODO | OUTSTANDING | S4 |
| End-of-transition packet order | **not documented**; the C# state machine encodes a conservative assumption (§5) | OUTSTANDING | §8 |
| M/E index of the booth unit | assumed 0 (one M/E); confirm from `_top`/`_MeC` | MEASURED (end-to-end, 2026-12-13) / OUTSTANDING (`_top`/`_MeC`) | §8 |
| Firmware / protocol version | **never asserted here** | OUTSTANDING | §8 |

#### Verified on the rig, 2026-12-13

`AtemSwitcher` — not the simulator — ran against the booth unit while the operator pressed the ATEM
program input keys for Cam-1 and Cam-3 on the Stream Deck (program input selection, not the `CUT`
transition key and not the camera-control pages). The client connected in under a second, reported a
correct `Stable` snapshot at connect, and emitted a new snapshot when Live moved from 3 to 1. The
unit identifies itself to Companion as a `1 M/E Constellation HD`.

This settles on the real hardware that the session handshake completes, `PrgI`/`PrvI` decode into
the states the app expects, the M/E-0 assumption holds for this unit, and a program change made from
Companion is tracked. It does **not** settle the packet-level rows above: no datagrams were
captured, so the raw handshake bytes, the firmware/protocol version, the `PrvI` bytes 4–7 and the
end-of-transition packet order stay OUTSTANDING, and an auto transition was not exercised.

**Decision: outgoing Live does not become Next.** Next read 3 at the first connect and still read 3
while Live moved 5 → 1 → 3 → 1 under program-direct keys. A program bus key changes `PrgI` and leaves
`PrvI` where the operator put it; only a Cut or Fade swaps the two buses. So "the outgoing Live
becomes Next" cannot be assumed when Companion uses program-direct keys. ShoresVid reads `PrvI` for
Next and never infers it from the outgoing Live; the state machine already moves Live alone on a
program change (`A_program_change_moves_live_without_moving_next`). No datagram was captured, so
whether the switcher sends a `PrvI` repeat or nothing at all is still unconfirmed, but the decision
does not depend on which: Next is what `PrvI` says, not a guess from the previous `PrgI`.

---

## 2. Framing

### 2.1 Packet header (THIRD-PARTY)

The first 16-bit big-endian word mixes the flags and the total length:

```
bits 15..11   5 flag bits
bits 10..0    11-bit length, 0..2047, including the 12-byte header
```

so `flags=0x01` and `length=12` encode as the word `0x080C` (`08 0C` on the wire). SKAARHOJ's
`(headerCmd << 3) | (highByte(length) & 0x07)` produces the same byte [S4]. The length must
match the datagram; a mismatch is treated as malformed rather than guessed.

The remaining header fields, in order: session id (`u16`), acked packet id (`u16`, used with
`AckReply`), retransmit request (`u16`, used with `RetransmitRequest`), reserved (`u16`; the
`0x61` end-of-dump quirk lives here), packet id (`u16`) [S1, S2, S4].

The packet id is a 15-bit space. LibAtem wraps at `1 << 15` and does not advance the id for
ACK or SYN packets [S4]. This client does the same: pure ACKs keep id 0, reliable packets
start at 1.

### 2.2 Command blocks (THIRD-PARTY)

A packet longer than 12 bytes carries one or more command blocks back to back:

```
u16  length, including this 8-byte header, multiple of 4
u16  padding / unknown (usually zero)
4×u8 ASCII command name
...  data, padded to a four-byte boundary
```

The decoder walks blocks until the payload is exhausted. A block shorter than 8, or one whose
length runs past the packet, makes the whole datagram malformed. A non-printable name does too.
[Inference: the last rule is ours; the format itself is S1/S4.]

The handshake reply is the exception: it is a `NewSessionId` packet whose eight payload bytes
are a status, not a command block. Treating it as commands rejects a perfectly good handshake —
this was a real bug caught by the simulated ATEM, and the codec now special-cases the flag.

### 2.3 Handshake (THIRD-PARTY)

1. Client → switcher: `NewSessionId` (0x02), a random non-zero session id, packet id 0,
   8-byte payload `01 00 00 00 00 00 00 00`. Total length 20. [S1]
2. Switcher → client: a packet with `NewSessionId` set. The first payload byte is the status:
   `0x02` accepted, `0x04` restart the handshake. [S1]
3. Client → switcher: an ACK for the hello packet id. [S1, S4]
4. The switcher dumps its whole state in a few large packets, ending with `InCm` and an empty
   reliable packet. [S1, S4]

The session id is the ambiguous part. OpenSwitcher says the hello reply *matches the temporary
id you sent*, and that after the ACK "your random session id is no longer valid and the client
should take the session id from the next packet the switcher sends" [S1]. atem-connection and
LibAtem adopt the id from the hello reply instead [S4, S2]. Both shapes exist in the wild.

**Assumption encoded in the client:** the hello reply id is used to ACK the handshake; the id
for the session is adopted from the first **command-bearing** packet after it. That works
whether the switcher echoes the temporary id or assigns a new one, and is tested both ways
against the simulated ATEM (`EchoTemporarySessionIdInHello`).

The ACK for the empty packet that closes the dump is also murky. OpenSwitcher says the ACK's
"remote sequence number" field must be set to `0x61` [S1]; LibAtem simply ACKs with id 0 and
does not do this [S4]. The field is a 16-bit big-endian value at bytes 8–9, so this client
writes `00 61`. If the booth unit ignores it, it is harmless; if it expects it, it is the field
the description names.

---

## 3. The commands this app reads

All three are **ToClient** broadcasts: the switcher pushes them on change and in the initial
dump. This app never sends a set command.

### 3.1 `PrgI` — program input (THIRD-PARTY)

```
byte 0      M/E index (0-based; 0 = M/E 1)
bytes 2-3   source, u16 big-endian
length      4
```

LibAtem's `ProgramInputGetCommand` and bmdctl's state table agree [S3, S4]. Source numbers are
the ATEM video-source enum: 0 = black, 1.. = physical inputs, 1000 = colour bars, 2001+ =
media players, etc. The app does not translate them; the config's `switcherInput` is the only
camera mapping it trusts.

### 3.2 `PrvI` — preview input (THIRD-PARTY)

```
byte 0      M/E index
bytes 2-3   source, u16 big-endian
bytes 4-7   00 0A 13 01 in LibAtem's serializer, with a TODO
length      8
```

LibAtem's `PreviewInputGetCommand` writes those four bytes as a constant and never exposes
them [S4]; bmdctl labels something in the packet `in_program` but gives no offset [S2]. The
app ignores bytes 4–7 entirely. Their meaning is OUTSTANDING (§8).

### 3.3 `TrPs` — transition position (THIRD-PARTY)

```
byte 0      M/E index
byte 1      in-transition flag, bit 0
byte 2      frames remaining, 0..250
bytes 4-5   handle position, u16, 0..9999 (0..0.9999)
length      8
```

LibAtem's `TransitionPositionGetCommand`, bmdctl's state table and SKAARHOJ's parser agree on
the offsets [S2, S3, S4]. The Blackmagic SDK separately defines `GetInTransition` as "whether
a transition is occurring" and `GetTransitionPosition`/`GetTransitionFramesRemaining` [B1],
which is the semantic this app needs and does not expose: the wire flag is the source.

### 3.4 `InCm` and the rest of the dump (THIRD-PARTY)

`InCm` marks the end of the initial state dump [S1, S2]. The app does **not** wait for it: the
ticket's rule is "unknown until the handshake completes and both program and preview inputs
have been received", and those two commands are the only inputs to that decision. A dump that
omits one of them leaves the snapshot `Unknown` — which is the fail-closed answer.

`_ver`, `_pin`, `_top`, `_MeC` and the tally commands are logged by nothing in this ticket and
are not parsed. `_ver` is the protocol version and must be captured, not invented.

---

## 4. Keepalive, ACKs and reconnect

- Every packet with `AckRequest` must be ACKed, or the switcher retransmits. ACKs may be
  batched in real clients; this client ACKs each one immediately (volume is tiny). [S1, S2]
- The switcher sends its own keepalive/idle packets. One capture project measures them by
  listening passively for 12 s [S2]; another says idle sessions die in 1–5 s without traffic
  and recommends a client ping [S2]. These are not contradictory — the device can keepalive
  and still be dropped if the *client* stops answering.
- **Assumption encoded in the client:** send an empty reliable packet
  (`AckRequest`, length 12, no commands) every `KeepAliveInterval` (default 1 s). The switcher
  answers an empty reliable packet with an ACK [S2], which also gives the client inbound
  traffic to prove the link is alive. `TiRq` is another documented no-op/keepalive [S2]; it is
  not used because it adds a command the app does not otherwise need.
- Silence beyond `SilenceTimeout` (default 5 s) is treated as a dead session: close the socket,
  mark the snapshot `Unknown`, keep the last values only as `LastKnown`, and reconnect.
- Reconnect is a fresh socket and a fresh random session id. **No state is restored**; the new
  session must produce a handshake and both inputs again before anything is usable.

The real idle interval, and whether this client's ping is required or merely tolerated, are
OUTSTANDING (§8).

---

## 5. The transition ambiguity, and the rule the app encodes

A transition is a fade/wipe from the current `PrgI` to the current `PrvI`. The user-facing
question is: during a fade, which inputs are "on air"? The conservative answer is **both**.
The SDK's `GetInTransition` exists exactly to say a change is underway [B1], and the project's
`GLOSSARY.md` says the guard treats both the outgoing and incoming inputs as Live.

What the public wire description does **not** fix is the order at the *end* of a transition:

- `PrgI` and `PrvI` must swap when the transition completes (the old preview becomes program).
- `TrPs` must go back to `InTransition = false`.
- Nothing says whether the switcher sends the swapped inputs before, with, or after the
  `TrPs` that ends the transition.

If `TrPs(false)` arrived first and the app immediately reported `Stable` with the pre-transition
`PrgI`, it would briefly name the outgoing input as Live when it is no longer on air — a
fail-open window for the guard. The app therefore keeps the phase `InTransition` (both inputs
on air) after the transition ends until **both** `PrgI` and `PrvI` have been seen again. Only
then does it report `Stable`. If one never arrives, the state stays `InTransition` and then
falls to `Unknown` on silence; it never guesses the swap.

This is an **INFERENCE**, tested in `SwitcherStateMachineTests`
(`The_end_of_a_transition_waits_for_both_inputs_before_reporting_stable`) and in the simulated
end-to-end transition test. Capture the real packet order in §8 to confirm or replace it.

A Cut transition is simpler: no `TrPs(true)` is seen, `PrgI` and `PrvI` swap, and the app moves
straight from one stable pair to the next. A **program-direct** key is not a Cut: it changes `PrgI`
only, `PrvI` (Next) stays where it was, and the app updates Live without assuming the outgoing Live
became Next (see the rig observation above).

---

## 6. Why Live is `PrgI`, not tally

`docs/companion/gaps.md` G8 fixes the definition: Live is the program bus of M/E 1, not a tally
bit, not a USK/DSK fill, not an aux, and not "whatever the stream shows". `PrgI` is the program
bus directly; `TlIn` is a derived tally and adds a second source of truth. This app reads
`PrgI` and `PrvI` only.

The booth switcher is a Blackmagic ATEM 1 M/E Constellation HD. One M/E means M/E index 0 is
the only index; the client explicitly ignores `PrgI`/`PrvI`/`TrPs` for any other index rather
than accepting a 2 M/E packet shape. That the unit is one M/E is **INFERENCE** from the model
name and the ticket; confirm `_top`/`_MeC` on the device (§8) before trusting the index filter
on a different switcher.

Confirming that the stream and room screens are fed from program (or an aux that follows
program) is still the open question G8 records; this ticket cannot answer it from UDP.

---

## 7. What the app does with the numbers

- `config.json` `switcher { host, port }` supplies the endpoint. Nothing else in the config
  changes; silence, keepalive and reconnect delays are constructor defaults on
  `AtemSwitcherOptions`.
- `camera.switcherInput` is resolved once at load into `SwitcherInputMap`. A later edit of the
  config object cannot re-point a camera, and an input no camera claims is unmapped (G9).
- `ISwitcherState.Current` is the only port consumers need. `Live`/`Next` are `null` whenever
  `Phase` is `Unknown`; `LastKnown` is a separate, timestamped record and is never substituted
  for them.

---

## 8. Runbook: what to capture at the desk

Prerequisites: the ATEM is powered and reachable at `192.168.10.159`; the PC is on the same
VLAN; Windows Firewall allows UDP 9910 both ways; Companion may stay connected (the switcher
tolerates multiple controllers, ADR 0001). Capture with Wireshark, filter `udp.port == 9910`,
"Save all packets". Record the ATEM model, firmware and the exact app build in the capture
notes. **Do not write a firmware or protocol version into this file until it is read from the
device.**

### Step 1 — handshake and first dump

1. Start ShoresVid (or a throwaway `AtemSwitcher` host) with debug logging.
2. Capture the first 30 s.

Record, byte for byte:

- the client SYN (expect `10 14 <session> 00 00 00 00 00 00 00 00 01 00 00 00 00 00 00 00`);
- the hello reply: its flags (does it also set `AckRequest`?), its session id (temporary or
  assigned?), its status byte, and its length;
- the client ACK and whether the switcher accepts it;
- the first state packet: its session id (does it differ from the hello reply?), flags, length,
  and the command names in order;
- the empty packet that closes the dump: length, flags, packet id;
- the client's ACK for it: what the switcher actually expects in bytes 8–9 (`00 61` or
  something else), and whether omitting it changes anything.

### Step 2 — `PrgI`, `PrvI`, `TrPs` on a cut

Cut between two inputs 5 times. For each, record the exact `PrgI` and `PrvI` packets (both
directions of the swap) and whether a `TrPs` packet appears at all. Note whether the two
commands arrive in one packet or two, and in which order. Confirm bytes 4–7 of `PrvI` are the
constant `00 0A 13 01` on this firmware. Then press a program-direct key for a different input and
record any `PrgI`/`PrvI` packets: expect `PrgI` to change and `PrvI` to stay, confirming Next is not
the outgoing Live.

### Step 3 — a real fade

Run a 2 s mix. Record every `TrPs` packet with timestamps and every `PrgI`/`PrvI` change.
Answer:

1. Does `TrPs.InTransition` go true at the start and false at the end?
2. Are the swapped `PrgI`/`PrvI` sent before, with, or after `TrPs(false)`?
3. Is `PrgI` still the outgoing input while `InTransition` is true?

This directly tests the §5 assumption. If the order is "inputs first, then `TrPs(false)`", the
conservative rule can be simplified; if it is "`TrPs(false)` first", the rule is required.

### Step 4 — idle and reconnect

1. Leave the client connected and idle for 60 s. Record every packet from the switcher and the
   interval; note whether the client's empty reliable pings are ACKed and whether the session
   would survive without them (try both).
2. Pull the network cable for 10 s. Record how long the client takes to report `Unknown`, and
   whether the switcher accepts the reconnect with a new session id.
3. While disconnected, change program/preview at the switcher, then reconnect. Confirm the
   client reports `Unknown` until the new dump supplies both inputs — the simulated test
   asserts this, but only the real unit proves it.

### Step 5 — topology and version

Capture `_ver`, `_pin`, `_top` and `_MeC` from the dump and record the protocol version and the
M/E count. This is the only way to fill the two OUTSTANDING version/topology rows. Do not
infer them from the model name.

### Step 6 — record the capture

Attach the `.pcapng` (or a sanitised, packet-level excerpt) to issue #11 and update this file's
tables. The tests in `tests/ShoresVid.Core.Tests/Switcher` should then be updated with the
measured fixtures, replacing the hand-built ones where they differ.

---

## 9. What remains OUTSTANDING, in one list

| # | Unknown | Consequence | How to settle |
| --- | --- | --- | --- |
| 1 | Handshake reply flags/status/session id shape | A wrong assumption can make a real switcher unreachable | §8 step 1 |
| 2 | Whether the `0x61` end-of-dump ACK is required, and which byte | At worst the switcher retransmits or stalls on connect | §8 step 1 |
| 3 | `PrvI` bytes 4–7 meaning | None today (ignored); may matter if a future field is needed | §8 step 2 |
| 4 | End-of-transition packet order (`TrPs` vs swapped inputs) | Determines whether the conservative §5 rule can be relaxed | §8 step 3 |
| 5 | Device keepalive interval and whether client pings are required | Reconnect churn, or a session that works only because of the ping | §8 step 4 |
| 6 | Real idle-to-disconnect time | Tuning `SilenceTimeout` (currently 5 s) | §8 step 4 |
| 7 | M/E count and index on the booth unit | The index filter assumes 0 | §8 step 5 |
| 8 | Firmware and BMDP protocol version | Do not assert; only the device knows | §8 step 5 |
| 9 | Whether the stream is fed from program or an independently switchable aux | G8's real question; UDP cannot answer it | At the desk, follow the SDI/stream path |
| 10 | Whether two controllers (ShoresVid + Companion) contend beyond ordinary UDP | ADR 0001 already permits read-only sharing; contention is unmeasured | §8 step 4 with Companion connected |

---

## 10. Sources

| ID | Source | Used for |
| --- | --- | --- |
| S1 | [OpenSwitcher — The low level UDP protocol](https://docs.openswitcher.org/udptransport.html) | 12-byte header, length semantics, flag bits, SYN/handshake payload, status bytes, session adoption, `0x61` end-of-dump ACK, command framing |
| S2 | [bmdctl `SURFACE-atem.md`](https://github.com/lucas-romanenko/bmdctl/blob/main/docs/SURFACE-atem.md) (ports atemwire) | `PrgI`/`PrvI`/`TrPs` field names and ranges, `InCm`, empty reliable packet ACK, `TiRq` as a keepalive, handshake packet ids, idle-session behaviour |
| S3 | [atem.julusian.dev — Commands](https://atem.julusian.dev/commands) and [Protocol](https://atem.julusian.dev/protocol) | Packet/command encoding, `PrgI` payload 4, `PrvI` payload 8, `TrPs` payload 8 and field offsets, `InCm`, packet-id range |
| S4 | [LibAtem](https://github.com/LibAtem/LibAtem) — `PreviewInputGetCommand.cs`, `TransitionPositionGetCommand.cs`, `AtemConnection.cs` | Corroborating field layouts, the constant `PrvI` bytes 4–7, 15-bit packet id, ACK behaviour (and the absence of the `0x61` quirk) |
| S5 | [SKAARHOJ Arduino ATEM library](https://github.com/kasperskaarhoj/SKAARHOJ-Open-Engineering/tree/master/ArduinoLibs/ATEM) (`ATEM.h`, `ATEM.cpp`) | Flag constants, first-word packing, `PrgI`/`TrPs` byte offsets, init-dump handling |
| S6 | [ATEMProxy — `docs/PROTOCOL.md`](https://github.com/NewDayNaz/ATEMProxy/blob/main/docs/PROTOCOL.md) | Independent summary of flags, handshake ids, `0x61`, idle pings; used only as corroboration |
| S7 | [node-atem unofficial specification](https://github.com/miyukki/node-atem/blob/master/specification.md) | Port 9910 and the general packet shape; its `PrgI` diagram is garbled and was **not** used for offsets |
| B1 | [Blackmagic ATEM Switchers SDK manual](https://documents.blackmagicdesign.com/DeveloperManuals/ATEMSDKManual.pdf) | Meaning of program/preview, `GetInTransition`, `GetTransitionPosition`, `GetTransitionFramesRemaining`; not the wire format |
| B2 | [Blackmagic ATEM Constellation HD](https://www.blackmagicdesign.com/products/atemconstellationhd) | Product family context only; the M/E count of the booth unit is still to be confirmed from `_top`/`_MeC` |

### Appendix — the byte fixtures in the tests

The codec tests use hand-written datagrams, not encoder output, so an encoder bug cannot make
them pass. The five fixtures that matter:

```
handshake     10 14 13 37 00 00 00 00 00 00 00 00 01 00 00 00 00 00 00 00
ack           80 0C 80 01 00 00 00 00 00 00 00 00
keepalive     08 0C 80 01 00 00 00 00 00 00 00 01
PrgI packet   08 18 80 01 00 00 00 00 00 00 00 05
              00 0C 00 00 50 72 67 49 00 00 00 03
TrPs command  00 10 00 00 54 72 50 73 00 01 28 00 13 88 00 00
```

The simulated ATEM in `tests/ShoresVid.Core.Tests/Switcher/SimulatedAtem.cs` speaks these
packets on loopback, including the "hello echoes the temporary id" shape, silence, malformed
bytes and a partial dump. That is the end-to-end proof available without the hardware; the
captures in §8 are the proof against it.
