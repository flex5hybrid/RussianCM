"""Forward commands from one Twitch channel to the CM14 CMTV status API."""
import asyncio
import json
import logging
import os
import re
import ssl
import time
from urllib.error import HTTPError
from urllib.parse import urlencode
from urllib.request import Request, urlopen

COMMANDS = {"help", "ping", "follow", "getmobs", "changeperspective", "fixchat", "link"}
PRIVMSG = re.compile(r"^@([^ ]+) :([a-zA-Z0-9_]+)![^ ]+ PRIVMSG #([a-zA-Z0-9_]+) :!(\w+)(?: (.*))?$")


def chat_command(line, channel, bot):
    match = PRIVMSG.fullmatch(line)
    if not match:
        return None
    tags, login, room, command, args = match.groups()
    if room.lower() != channel or login.lower() == bot or command.lower() not in COMMANDS:
        return None
    tags = dict(tag.split("=", 1) for tag in tags.split(";") if "=" in tag)
    # Shared Chat may deliver a message originating in a different channel.
    if tags.get("source-room-id", tags.get("room-id")) != tags.get("room-id"):
        return None
    user = tags.get("user-id", "")
    if not user.isascii() or not user.isdecimal():
        return None
    return {"command": command.lower(), "args": (args or "").strip(),
            "username": login, "user_id": user,
            "is_moderator": tags.get("mod") == "1" or "broadcaster/1" in tags.get("badges", "").split(",")}


def request(url, token, data=None, headers=None):
    body = None if data is None else json.dumps(data).encode()
    req = Request(url, data=body, headers={"Authorization": "Bearer " + token,
                  "Content-Type": "application/json", **(headers or {})})
    with urlopen(req, timeout=10) as response:
        content = response.read()
        return json.loads(content) if content else {}


def validate(token):
    return request("https://id.twitch.tv/oauth2/validate", token)


def sync_subscribers(channel, token, api, key):
    identity = validate(token)
    if identity["login"] != channel or "channel:read:subscriptions" not in identity["scopes"]:
        raise ValueError("The subscription token must belong to the broadcaster and authorize reading subscriptions")
    query = {"broadcaster_id": identity["user_id"], "first": 100}
    users = []
    while True:
        page = request("https://api.twitch.tv/helix/subscriptions?" + urlencode(query),
                       token, headers={"Client-Id": identity["client_id"]})
        users.extend(int(sub["user_id"]) for sub in page["data"])
        cursor = page.get("pagination", {}).get("cursor")
        if not cursor:
            break
        query["after"] = cursor
    request(api + "/subscribers", key, users)


def relay_command(api, key, command):
    try:
        return request(api + "/command", key, command)["response"]
    except HTTPError as error:
        try:
            return json.loads(error.read())["response"]
        except (ValueError, KeyError):
            return f"CMTV returned HTTP {error.code}."


async def serve(channel, bot_token, api, key):
    identity = await asyncio.to_thread(validate, bot_token)
    if not {"chat:read", "chat:edit"} <= set(identity["scopes"]):
        raise ValueError("Bot token requires chat:read and chat:edit")
    bot = identity["login"].lower()
    reader, writer = await asyncio.open_connection("irc.chat.twitch.tv", 6697, ssl=ssl.create_default_context())

    async def send(line):
        writer.write((line + "\r\n").encode())
        await writer.drain()

    queue = asyncio.Queue(maxsize=20)

    async def reply():
        while True:
            command = await queue.get()
            try:
                response = await asyncio.to_thread(relay_command, api, key, command)
            except (OSError, ValueError, KeyError):
                logging.exception("CMTV command delivery failed")
                response = "CMTV is unavailable."
            # IRC frames have a byte limit. Sender-controlled text stays inside one chat message.
            text = " ".join(response.split()).encode()[:440].decode("utf-8", "ignore")
            await send(f"PRIVMSG #{channel} :CMTV • {text}")
            await asyncio.sleep(1.6)

    replies = asyncio.create_task(reply())
    try:
        await send("CAP REQ :twitch.tv/tags twitch.tv/commands")
        await send("PASS oauth:" + bot_token)
        await send("NICK " + bot)
        await send("JOIN #" + channel)
        logging.info("Connecting to #%s as %s", channel, bot)
        # Revalidate the user token at least hourly, including on quiet channels.
        until = time.monotonic() + 3500
        while time.monotonic() < until:
            raw = await asyncio.wait_for(reader.readline(), timeout=min(360, max(1, until - time.monotonic())))
            if not raw:
                break
            line = raw.decode("utf-8", "replace").rstrip("\r\n")
            if line.startswith("PING "):
                await send("PONG " + line[5:])
            elif line == ":tmi.twitch.tv RECONNECT":
                break
            else:
                command = chat_command(line, channel, bot)
                if command and not queue.full():
                    queue.put_nowait(command)
            if replies.done():
                await replies
    finally:
        replies.cancel()
        await asyncio.gather(replies, return_exceptions=True)
        writer.close()
        await writer.wait_closed()


async def main():
    channel = os.environ["TWITCH_CHANNEL"].lower()
    if not re.fullmatch(r"[a-z0-9_]{1,25}", channel):
        raise ValueError("Invalid TWITCH_CHANNEL")
    api = os.environ["CMTV_API_URL"].rstrip("/")
    key = os.environ["CMTV_API_TOKEN"]
    token = os.environ["TWITCH_BOT_TOKEN"]
    broadcaster = os.environ.get("TWITCH_BROADCASTER_TOKEN")
    if not api.startswith(("http://127.0.0.1:", "http://localhost:", "https://")):
        raise ValueError("Use a loopback HTTP or HTTPS CMTV_API_URL")

    async def refresh_subscribers():
        while True:
            try:
                await asyncio.to_thread(sync_subscribers, channel, broadcaster, api, key)
            except (OSError, ValueError, KeyError):
                logging.exception("Subscriber refresh failed")
            await asyncio.sleep(3300)

    subscription_task = asyncio.create_task(refresh_subscribers()) if broadcaster else None
    try:
        while True:
            try:
                await serve(channel, token, api, key)
            except (OSError, ValueError, KeyError):
                logging.exception("Twitch chat connection failed")
            await asyncio.sleep(10)
    finally:
        if subscription_task:
            subscription_task.cancel()


if __name__ == "__main__":
    logging.basicConfig(level=logging.INFO)
    asyncio.run(main())
