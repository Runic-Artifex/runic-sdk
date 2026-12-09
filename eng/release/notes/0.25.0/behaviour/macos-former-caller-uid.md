- **macOS: a privileged program written for 0.24 still gets the caller's user ID.** The program the privileged daemon
  starts receives `RAX_CALLER_UID`, and through 1.0.x also `RUNIC_CALLER_UID` with the same value, the name 0.24 set <!-- rax-rename: keep -->
  (D099.2). Read `RAX_CALLER_UID` in new programs.
