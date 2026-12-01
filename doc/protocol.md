# XuruVoip Network Protocol (v2)

This document specifies the wire protocol between the XuruVoip client and server. It is the reference for both implementations.

Go back to the [README](../README.md). Operational notes (ports, firewall, upgrades) are in the [Server Guide](server_guide.md).

| Item | Value |
| :--- | :--- |
| Protocol version | `2` |
| Server accepted range | `MinProtocolVersion = 2`, `MaxProtocolVersion = 2` |
| Position channel | [WebSocket][rfc6455] over TLS (`wss://`), default port `8888` |
| Audio channel | UDP, default port `8889`, [Opus][rfc6716] payloads |
| Byte order | Little-endian for every multi-byte field |

The protocol version is an integer, independent from the application version. It is incremented only when the wire format or the handshake changes in an incompatible way. The server accepts any version in `[MinProtocolVersion, MaxProtocolVersion]`, which allows a transition period where two versions are supported.

| Application release | Protocol version |
| :--- | :--- |
| 1.0.0-RC1 and earlier | `1` (no version field) |
| 1.0.0-RC2 and later | `2` |

Protocol v1 and v2 are not compatible: a v2 server rejects v1 clients (1.2), and a v2 client reports `server_outdated` against a v1 server (1.4).

## 1. Position channel (WebSocket)

### 1.1 Join

The first message sent by the client must be `join`, within 10 seconds of the connection.

```json
{
  "type": "join",
  "protocol": 2,
  "client_version": "1.1.0",
  "token": "<server password>",
  "name": "Pilot_42",
  "password": "<player password>",
  "channel": "General",
  "hwid": "<hardware id>",
  "language": "fr"
}
```

A `join` without `protocol` is treated as protocol version `1`.

### 1.2 Version check

The version check runs before any authentication.

| Condition | `reason` |
| :--- | :--- |
| `protocol < MinProtocolVersion` | `unsupported_version` (the client must be updated) |
| `protocol > MaxProtocolVersion` | `server_outdated` (the server must be updated) |

The server sends the error, then closes the connection with WebSocket close code `4001`:

```json
{
  "type": "error",
  "reason": "unsupported_version",
  "message": "Client protocol 1 is not supported (server accepts 2 to 2). Please update XuruVoip.",
  "min_protocol": 2,
  "max_protocol": 2,
  "server_version": "1.1.0"
}
```

Clients that do not know these reasons still display `message` or a generic error, because every error uses the same `{type, reason, message}` shape.

### 1.3 Player names

Names must match `^[A-Za-z0-9_-]{3,32}$` and must not start with `__` (reserved for local client tracks). Otherwise the server answers `reason: "invalid_name"`.

Names are case-insensitive. After authentication the server uses the name stored in the database as the canonical name, so `alice` logs into the account `Alice` and appears as `Alice` to everyone.

### 1.4 Welcome

On success the server sends `welcome`. Fields added in v2:

| Field | Type | Description |
| :--- | :--- | :--- |
| `protocol` | int | Protocol version used for this session (the client's version) |
| `server_version` | string | Server application version |
| `my_name` | string | Canonical player name |
| `my_sid` | int | Session ID of this player (see 2.2) |
| `players[].sid` | int | Session ID of each connected player |

The `join` broadcast sent to other players also carries `sid`. The `leave` broadcast identifies the player by `name`; clients drop the matching `sid` entry.

A client that receives a `welcome` without `my_sid` is talking to a protocol v1 server and reports `server_outdated` without retrying.

### 1.5 Connection lifetime

| Rule | Value |
| :--- | :--- |
| Read deadline | The server closes a connection that sends nothing (message or pong) for 60 seconds. The client sends a JSON `ping` every 10 seconds. |
| Server keepalive | The server sends WebSocket ping frames every 20 seconds. |
| Client liveness | The server answers each JSON `ping` with `{"type":"pong"}`. The client treats a connection with no message for 45 seconds as dead and reconnects. Each client send times out after 5 seconds. |
| Activity timeout | A player without any activity for 30 seconds is removed. |
| Slow consumer | Outgoing messages are queued per connection (256 messages, 5 second write deadline). A client whose queue is full is disconnected. |

Every removal (disconnect, timeout, kick, ban, slow consumer) broadcasts `leave` to the other players and the admins, and releases the player's hail call and intercom state.

### 1.6 Error reasons

| `reason` | Meaning |
| :--- | :--- |
| `unsupported_version` | Client protocol too old |
| `server_outdated` | Client protocol newer than the server supports |
| `invalid_name` | Name does not follow the rules in 1.3 |
| `invalid_token` | Wrong server password |
| `invalid_password` | Wrong or empty player password |
| `player_banned` | Account, IP or HWID banned |
| `server_full` | Player limit reached |
| `db_error` | Internal error |

### 1.7 Position messages

The client sends its position with `pos`. Coordinates are in metres, relative to `zone`.

```json
{
  "type": "pos",
  "pos": {
    "x": 4.74, "y": -18.77, "z": 0.98,
    "zone": "oc_a18_sp_int",
    "container_id": "", "container_name": "",
    "parent_zone": "ooc_stanton_3_arccorp",
    "parent_x": -748272.9, "parent_y": -103644.4, "parent_z": -263819.6,
    "shard": "pub_euw1b_13165946_420"
  },
  "ts_capture": 1764507019.5
}
```

| Field | Required | Description |
| :--- | :--- | :--- |
| `x`, `y`, `z`, `zone` | yes | Local position and its zone (normalized: lowercase, words joined by `_`) |
| `container_id`, `container_name` | no | Vehicle container, used for proximity and the ship intercom |
| `parent_zone`, `parent_x`, `parent_y`, `parent_z` | no | Parent frame: the same player in the enclosing frame. The client uses the first overlay line after the local one whose zone starts with `ooc_` (planet or object container), else the first `solarsystem...` line. Omitted when unknown (Game.log position source, older clients). |
| `shard` | no | Game server shard read from Game.log (`<Join PU> ... shard[...]`, `<Update Shard Id> New Shard Id: ...`). Omitted when unknown or when the player disabled Game.log confirmation. |

The server drops a `pos` whose coordinates (local or parent) are not finite or exceed `1e12` m, or whose `shard` or `parent_zone` is longer than 256 bytes. It broadcasts accepted positions as `{"type": "pos", "name": "...", "pos": {...}, "ts_capture": ...}` with the same fields.

When the position is no longer valid (the player left the game world), the client sends:

```json
{ "type": "position_clear" }
```

The server forgets the position (the player leaves proximity, a connected hail call ends with `out_of_range`, the ship intercom is left; radio is unaffected) and broadcasts `{"type": "position_clear", "name": "..."}` to the other players and the admins. The next `pos` restores everything.

These fields and the `position_clear` message are optional additions and do not change the protocol version: the server ignores unknown JSON fields and silently ignores unknown message types without closing the connection, and clients ignore unknown messages. An older server therefore accepts a newer client (it only ignores the shard, the parent frame and `position_clear`).

#### Proximity rule

Two positions are compared by `RelativeFrame` (`server/voip/core/proximity.go`), used by proximity audio, hail range and the relayed audio metadata:

1. When both shards are known and differ, the players are not near each other. An unknown shard on either side never filters.
2. Same container (non-empty `container_id`) or same zone (case-insensitive): local coordinates are compared.
3. Otherwise, when both carry the same `parent_zone`: parent coordinates are compared.
4. Otherwise the players are not near each other (a player without parent information needs the same zone).

Proximity audio also keeps its container rule: players in different containers do not hear each other. Ship PA additionally requires the same shard. The range is 50 m (10 m when either player uses whisper mode); the hail range is 5000 m.

## 2. Audio channel (UDP)

### 2.1 Packet types

Every datagram starts with a one-byte packet type.

| Type | Direction | Name |
| :--- | :--- | :--- |
| `0x01` | client to server | Audio |
| `0x02` | server to client | Relayed audio |
| `0x10` | client to server | Register |
| `0x11` | server to client | Register ACK |
| `0x12` | server to client | Register reject |
| `0x20` | client to server | Ping |
| `0x21` | server to client | Pong |

Unknown types are dropped silently. The maximum datagram size accepted by the server is 1300 bytes.

### 2.2 Session ID

The server assigns each connected player a session ID (`sid`), an unsigned 16-bit integer in `1..65535`, unique among connected players. It is sent in `welcome` and `join`. Relayed audio identifies the speaker by `sid` instead of by name.

`sid = 0` is reserved for external speakers that are not connected players (for example the Discord bridge). Packets with `sid = 0` carry the speaker name inline.

### 2.3 Register (`0x10`)

```
[0x10] [protocol u8] [sid u16] [ticket 32 bytes]
```

A v2 Register is exactly 36 bytes. `ticket` is the `audio_ticket` from `welcome`. The client sends Register once per second for the whole session. It serves both as the initial handshake and as a keepalive.

Server rules:

1. `protocol` outside the accepted range: reply Register reject with reason `2`.
2. Unknown `sid` or wrong ticket: reply reason `1`, and count a lockout failure for the source IP.
3. The first valid Register binds the ticket to the source address (IP and port). The ticket can only be bound while it has not expired (120 seconds after `welcome`). An expired, unbound ticket is rejected with reason `1`, without counting a lockout failure.
4. Once bound, a Register from any other address is rejected with reason `3`. A Register from the bound address is accepted even after expiry (keepalive).
5. A new `join` issues a new ticket and clears the binding.

### 2.4 Register ACK (`0x11`) and reject (`0x12`)

```
[0x11]
[0x12] [reason u8] [min_protocol u8] [max_protocol u8]
```

| Reason | Meaning | Client action |
| :--- | :--- | :--- |
| `1` | Invalid sid or ticket | Reconnect the position channel to get a new ticket |
| `2` | Unsupported protocol | Stop and show the version error |
| `3` | Ticket bound to another address | Reconnect the position channel to get a new ticket |

`min_protocol` and `max_protocol` are always present (the accepted range).

### 2.5 Audio (`0x01`)

```
[0x01] [seq u16] [audio_type u8] [opus payload]
```

| `audio_type` | Meaning |
| :--- | :--- |
| `0x00` | Proximity |
| `0x01` | Radio |
| `0x02` | Profile |
| `0x03` | PA |
| `0x04` | Hail |

`seq` is a per-client counter that wraps at 65535. An empty payload marks the end of a transmission. The server identifies the sender by the bound source address.

### 2.6 Relayed audio (`0x02`)

```
[0x02] [seq u16] [audio_type u8] [sid u16]
       [name_len u8] [name]            only when sid = 0
       [proximity metadata]            only when audio_type = 0x00
       [opus payload]
```

Proximity metadata:

```
[spatial u8] [distance f32] [max_range f32] [x f32] [y f32] [z f32]
```

`x`, `y` and `z` (speaker position) are present only when `spatial = 1`. Clients must drop packets whose float fields are not finite.

The speaker position is always expressed in the listener's local frame, so the client can pan it relative to its own local position, and `distance` is the distance computed in the frame used by the proximity rule (1.7). When both players share the local zone, it is the speaker's local position. When the parent frame was used, it is `listener_local + (speaker_parent - listener_parent)`: the distance is exact, but the direction is approximate because a local frame may be rotated relative to its parent.

Clients must accept relayed audio only from the server address they registered with, and drop packets with an unknown `sid`.

### 2.7 Ping (`0x20`) and pong (`0x21`)

```
[0x20] [payload, 0..64 bytes]
[0x21] [same payload]
```

Used by the network diagnostics. The server answers pings on the audio port and on the position port (UDP), with a per-IP rate limit. Pings larger than 65 bytes are dropped. No registration is required.

## 3. TLS certificate trust

The server uses a self-signed certificate. At startup it logs the certificate's SHA-256 fingerprint.

The client uses trust on first use (TOFU)[^tofu]:

1. On the first connection to a `host:port`, the client stores the certificate fingerprint.
2. On later connections, a different fingerprint blocks the connection. The client shows both fingerprints and lets the player trust the new certificate explicitly.

## 4. Companion API (local HTTP)

The client exposes a small HTTP API used by the Stream Deck plugin and by the phone dashboard. It is separate from the client-server protocol above and is not versioned with it.

| Item | Value |
| :--- | :--- |
| Default port | `8891` (`CompanionAppPort`) |
| Listening address | `127.0.0.1` by default; all interfaces only when **Allow access from the local network** (`CompanionAllowLan`) is enabled |
| Routes | `GET /` (dashboard page, embedded in the client from `client/Resources/Companion/dashboard.html`), `GET /api/status`, `POST /api/action` |

### 4.1 Authentication

| Caller | Requirements on `/api/*` |
| :--- | :--- |
| Same machine (`127.0.0.1` or `::1`) | Header `X-XuruVoip-Client` (any non-empty value, for example `streamdeck`) |
| Local network | Header `X-XuruVoip-Client` and header `X-XuruVoip-Token` equal to the installation token |

The installation token is a random 256-bit value generated by the client (stored encrypted with DPAPI[^dpapi] in `config.json`) and shown in the Companion settings, where it can be copied or regenerated. The QR code encodes `http://<ip>:<port>/#token=<token>`. The token sits in the URL fragment, which browsers never send to the server; the dashboard keeps it in local storage and sends it as a header.

Requiring a custom header blocks cross-site requests from web pages: browsers only allow custom headers after a [CORS][cors] preflight, and the API never answers preflights (`OPTIONS` returns `405`, no `Access-Control-*` headers are sent).

### 4.2 Request validation

| Check | Response on failure |
| :--- | :--- |
| `Host` is `localhost` or an IP literal, with an optional port (blocks DNS rebinding[^rebinding]) | `403` |
| `Origin`, when present, equals `http://<Host>` | `403` |
| Missing `X-XuruVoip-Client`, or missing or wrong token for a network caller | `401` |
| `POST` without `Content-Type: application/json` | `415` |
| Request headers larger than 8 KB | `431` |
| Body larger than 16 KB | `413` |
| Request not fully received within 5 seconds | connection closed |
| More than 16 concurrent connections | `503` |
| Unknown route | `404` |
| Wrong method for a route | `405` |
| Unknown `action`, invalid JSON, or a non-numeric or non-finite numeric parameter | `400` |
| Status snapshot not available within 2 seconds | `503` |

Numeric action parameters are clamped to their valid range before use.

[^rebinding]: DNS rebinding: a web page makes its own domain name resolve to a local address so the browser treats requests to the local service as same-origin.
[^tofu]: Trust on first use: the first certificate seen for a server is trusted and pinned; any later change is treated as a possible interception.
[^dpapi]: Data Protection API: a Windows service that encrypts data with a key tied to the Windows user account.

[rfc6455]: https://www.rfc-editor.org/rfc/rfc6455
[rfc6716]: https://www.rfc-editor.org/rfc/rfc6716
[cors]: https://fetch.spec.whatwg.org/#http-cors-protocol
