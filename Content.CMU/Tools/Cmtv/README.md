# CMTV for CM14

CMTV directs a dedicated SS14 observer account. The game produces the camera view and local speech captions. Capture the camera client's game window with your streaming software and send its video and audio to the stream URL.

## Enable the camera

Put the camera account's SS14 UUID and the public stream URL in the server configuration. Keep the account in the lobby. Once a round starts and the account's player data has loaded, the server joins it as an observer. A camera account already playing a character should return to the lobby or observe first.

```toml
[cmu]
cmtv_camera = "00000000-0000-0000-0000-000000000000"
cmtv_stream_url = "https://www.twitch.tv/YOUR_CHANNEL"
```

Replace both values. An empty camera ID or URL disables selection. Use a dedicated account without staff privileges. Capture the in-round CMTV view. The operator handles lobby and disconnect scenes in the streaming software.

The server selects among connected living characters. Dealing damage to a mob in the last 20 seconds takes priority, followed by recent movement or speech on the ground, then movement or speech elsewhere. After hijack, activity anywhere has the same priority. The selected player has ten seconds to decline. The same button hands off a live shot and excludes the account for five minutes. Major round events can temporarily take over the camera. Staff with the Fun permission can run `cmtvdirect "<character name>" [seconds]` to request a specific eligible player.

To check a packaged server, connect the camera account through the SS14 launcher with the stock engine version advertised by the candidate server. Join with a second account, move or speak, and decline the first warning. After the five-minute exclusion, allow a shot, move again, then hand off. The stream should follow the character only after the ten-second notice and cut away when they hand off.

## Connect Twitch chat

Set `cmu.cmtv_api_token` on the server to a random secret. The relay uses its own token, separate from the admin API. Supply these environment variables to the relay process and run `python twitch_relay.py` with Python 3.9 or newer.

| Variable | Value |
| --- | --- |
| `CMTV_API_URL` | CM14 status host including the path, for example `http://127.0.0.1:1212/cmtv`. Use HTTPS for a remote server. |
| `CMTV_API_TOKEN` | Same value as `cmu.cmtv_api_token`. |
| `TWITCH_CHANNEL` | Channel login without the leading #. |
| `TWITCH_BOT_TOKEN` | Twitch user access token for the bot with `chat:read` and `chat:edit`, without an `oauth:` prefix. |
| `TWITCH_BROADCASTER_TOKEN` | Optional broadcaster user access token with `channel:read:subscriptions` for the in-game subscriber badge. |

Generate the user tokens for your registered Twitch application. When an access token expires, supply a refreshed token and restart the relay. [Twitch OAuth](https://dev.twitch.tv/docs/authentication/getting-tokens-oauth/)

Viewers can use `!getmobs`, `!follow <character name>`, `!help`, `!fixchat`, and `!ping`. A successful follow requests a 60-second shot and gives the selected player the usual warning. Moderators and the broadcaster can use `!changeperspective`. To link accounts, enter `cmtvlink <your Twitch login>` in the in-game console and post the resulting `!link <code>` from that Twitch account within five minutes. Links survive server restarts in the server's `cmtv-links` user-data directory. Subscriber synchronization enables a CMTV star in OOC for linked subscribers.

## HTTP interface

All three routes use an `Authorization: Bearer <cmtv_api_token>` header. The game thread applies camera commands and validates the current round, target, opt-out, and cooldowns.

| Method and path | Payload or response |
| --- | --- |
| `GET /cmtv/active_mobs` | Returns `online` and a `data` array of the highest-priority active characters with name and tactical map icon/background states when available. |
| `POST /cmtv/command` | JSON fields `command`, `args`, `user_id`, `username`, and `is_moderator`. The trusted relay supplies Twitch identity and moderator status from authenticated chat metadata. Returns a JSON `response`. |
| `POST /cmtv/subscribers` | Array of numeric Twitch user IDs. Replaces the subscriber snapshot. A snapshot expires after two hours. |
