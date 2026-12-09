- **Generated WebView2 and browser profiles on Windows only open for the user.** A Runic Artifex Desktop window without
  `ProfilePath` keeps its WebView2 or installed browser profile in a new folder of the temporary folder. On Windows
  that folder inherited the temporary folder's permissions, so on a machine where other accounts have rights in `TEMP`
  they applied to the profile's cookies, storage and cache as well. As defence in depth, the folder is now created with
  an ACL of its own that grants only the user and SYSTEM, as the upload folder already was; on Linux and macOS it keeps
  mode 0700. The first generated profile of a run also deletes the generated profiles that a crashed run left once
  nothing in them changed for a day and no process uses them; a folder named in `ProfilePath` is never removed. See
  [Security notes](../../../packages/dotnet/RunicArtifex.Desktop/README.md#security-notes).
