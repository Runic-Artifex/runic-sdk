- **A stalled request body no longer keeps its connection open after the response.** On `RunicArtifex.Desktop.NativeServer`,
  a body read still waiting for the peer when its request completed stayed open, so a peer that stopped sending an
  upload's body held the connection after the host had answered, such as after the 408 of an upload that sent nothing
  for 30 seconds. The read now ends as failed when the request completes (`rax_server_read` reports
  `RAX_SERVER_BODY_READ_FAILED`), and the connection closes with the response.
