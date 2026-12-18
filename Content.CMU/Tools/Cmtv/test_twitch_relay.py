import json
import unittest
from http.server import BaseHTTPRequestHandler, HTTPServer
from threading import Thread
from unittest.mock import patch

from twitch_relay import chat_command, relay_command, sync_subscribers


class RelayTest(unittest.TestCase):
    def test_chat_identity_and_server_request(self):
        wire = "@mod=0;badges=subscriber/3;user-id=12 :alice!a@a PRIVMSG #cm14 :!follow Jane Doe"
        command = chat_command(wire, "cm14", "bot")
        self.assertEqual(command, {"command": "follow", "args": "Jane Doe", "username": "alice",
                                   "user_id": "12", "is_moderator": False})
        self.assertTrue(chat_command(wire.replace("subscriber/3", "broadcaster/1"), "cm14", "bot")["is_moderator"])
        self.assertTrue(chat_command(wire.replace("mod=0", "mod=1"), "cm14", "bot")["is_moderator"])
        self.assertIsNone(chat_command(wire, "another_room", "bot"))
        self.assertIsNone(chat_command(wire, "cm14", "alice"))

        received = []

        class GameApi(BaseHTTPRequestHandler):
            def do_POST(self):
                body = json.loads(self.rfile.read(int(self.headers["Content-Length"])))
                received.append((self.path, self.headers["Authorization"], body))
                self.send_response(429)
                self.end_headers()
                self.wfile.write(b'{"response":"Please wait."}')

            def log_message(self, *args):
                pass

        with HTTPServer(("127.0.0.1", 0), GameApi) as server:
            thread = Thread(target=server.handle_request, daemon=True)
            thread.start()
            self.assertEqual(relay_command(f"http://127.0.0.1:{server.server_port}/cmtv", "test-key", command),
                             "Please wait.")
            thread.join(timeout=2)
        self.assertEqual(received, [("/cmtv/command", "Bearer test-key", command)])

    def test_subscriber_snapshot_uses_every_page(self):
        with patch("twitch_relay.request") as http:
            http.side_effect = [
                {"login": "cm14", "user_id": "1", "client_id": "client", "scopes": ["channel:read:subscriptions"]},
                {"data": [{"user_id": "42"}], "pagination": {"cursor": "more"}},
                {"data": [{"user_id": "43"}], "pagination": {}},
                {},
            ]
            sync_subscribers("cm14", "broadcaster-token", "http://localhost/cmtv", "game-key")
            self.assertIn("after=more", http.call_args_list[2].args[0])
            http.assert_called_with("http://localhost/cmtv/subscribers", "game-key", [42, 43])


if __name__ == "__main__":
    unittest.main()
