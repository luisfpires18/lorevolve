# Audit: MCP picture upload transport and ChatGPT conversation exhaustion: open checks

Issue #611, plan and review on PR #633. Date: 2026-12-01. The measured findings were fixed by #635 ([LOREX-155]): file-first
tool text, file-failure wording and the `/mcp` body limit. The guard test stays in
`tests/LorEvolve.Api.Tests/McpImageTransportBudgetTests.cs`; the git history keeps the measurements and hypotheses.

Still open: the server cannot show which route ChatGPT used for the Corrupted Soldier upload, or how long the conversation
already was. Both need the owner's ChatGPT.

## Deferred owner checks

1. In ChatGPT, redo the Corrupted Soldier upload with the connector's tool-call details open: record whether the call used
   `image_file` or `image_base64`, and the argument size shown.
2. Whether ChatGPT offers a model-generated image as a file parameter, or only a user-uploaded file.
3. Whether Adobe or Drive connectors were enabled in that chat.
4. How long the conversation already was when the warning appeared.
5. A controlled run: three uploads in a fresh and in an already-long conversation, plus a no-upload control with the same
   number of turns, noting whether and when the warning appears.

## Visibility limits

LorEvolve MCP is stateless (`HttpServerSessionMode.Stateless`): the server sees no conversation, its length or its token
count. Fresh against long, and what ChatGPT does with a tool result, are client side. Everything measured here is bytes
on the wire in a test host.
