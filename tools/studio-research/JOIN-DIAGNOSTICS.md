# Local join diagnostics

The diagnostic build is local only. It is not installed in the live arbiter and
does not require a site deployment. Build to a separate output folder with
`dotnet build RyzonRCC/RyzonRCC.csproj -c Release -o <isolated-output>`.

Start an isolated server with `-join-diagnostics -logdir:<test-log-directory>`
in addition to its normal arguments. Set `RYZON_BIND_ADDRESS=127.0.0.1`, use a
spare test port, and point `-api:` at the test API. Do not direct the test build
at the production API. The option is disabled by default.

Each run writes a unique `joins-<port>-<run-id>.jsonl` file. It contains UTC
timestamps, generated connection IDs, numeric peer IDs, and fixed stage names.
Tickets, packet contents, usernames, and IP addresses are excluded from this
structured log. Existing verbose logs are separate and should not be shared
without review.

Run `./tools/studio-research/check-player-joins.ps1 -LogPath <file>` for a JSON
summary, or add `-Follow` to watch it.

| Event | What it establishes |
| --- | --- |
| transport_session_created | Server created a transport session; not a player join. |
| transport_connected | Incoming transport connection was reported; not authenticated. |
| ticket_rejected | Ticket parse or verification failed. |
| player_admitted | API verification succeeded and the server admitted this connection. |
| join_replication_sent | Full join sender completed; not proof of rendering. |
| join_replication_failed | Full join sender threw an exception. |
| read_marker_received | A client read marker arrived. The initial marker precedes full world replication, so it is not join-complete proof. |
| client_physics_received | An admitted connection sent a client physics message; not proof that the payload was valid or applied. |
| disconnected | Session ended, including whether it had been admitted. |

No admissions means no authenticated player join was observed in that run.
Synthetic harness events verify logging only and must never be reported as real
Player joins. A bootstrapper `-app` test without a game ticket is a startup test,
not an attempt to join a game server.
