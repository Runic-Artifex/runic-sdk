- **Refused uploads on Runic Artifex Desktop's Kestrel server now end as the upload rules say** (D089.6). A refused upload's
  connection ends right after the answer, without the rest of its body, where Kestrel read on for 5 seconds; a body
  that sends nothing for 30 seconds is answered 408 `timeout`, where Kestrel's minimum data rate failed it after 5
  seconds with 500 `failed`; and an upload whose window closes while its body is read is answered 410 `released`,
  where the window's close left Kestrel to answer an empty 500.
