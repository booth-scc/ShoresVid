# One owner per camera; Companion keeps the Stream Deck and the switcher

The booth already runs Bitfocus Companion 4.2.2 as the Stream Deck host, with `bmd-atem` and four `birddog-ptz` connections. ShoresVid needs exclusive control of each BirdDog to run a smooth Follow loop, but companion adds nothing in the way of preview or framing. We split ownership rather than replace: Companion keeps the Stream Deck and the switcher, ShoresVid owns the cameras, the previews and Follow, and Stream Deck camera buttons call ShoresVid's local API. Companion's `birddog-ptz` connections are disabled.

## Considered Options

- **ShoresVid replaces Companion.** Rejected: Companion is the Stream Deck host, so this means writing an Elgato plugin and re-authoring every existing page.
- **ShoresVid is previews only, all commands through Companion's HTTP API.** Rejected: fine camera steering through Companion's action queue cannot hold a continuous follow loop.
- **Both drive the cameras directly.** Rejected: two controllers on one lens produce the "waiting for control" class of failure, and a Stream Deck pan press would fight an active Follow.

## Consequences

- The Stream Deck never needs re-authoring, only re-pointing.
- The switcher tolerates multiple clients, so both apps may read it; cameras do not, so only ShoresVid may write to them.
- Every camera-moving button on the Stream Deck becomes an API call into ShoresVid, and must fail safely if ShoresVid is not running.
