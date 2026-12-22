# Convert ZIP to TAR

Use **Convert ZIP to TAR** for one ordinary, single-disk ZIP. CtxDrop streams its members through bounded memory into a new uncompressed USTAR file. It does not extract any members to disk. An existing TAR keeps its bytes and the new output gets a different name.

Selection is limited to one ZIP per run. Local headers, names, sizes, flags, methods, and data descriptors must agree with the central directory. Members must be stored contiguously in central-directory order, without an executable prefix or unreferenced payload. ZIP versions requiring features beyond version 2.0 are rejected.

The action keeps validated ASCII member names, original order, regular file bytes, and explicit directory entries (including empty directories). It verifies decoded file lengths and CRC-32 before publishing. Access and modification dates, permission bits, owner and group, compression settings, entry comments, and optional time or owner fields are not copied. The TAR uses the Unix epoch, owner and group ID 0 with no names, file mode 0644, and directory mode 0755.

Limits: 128 MiB ZIP, 120 MiB total decoded payload, 16 MiB per member, 2,000 entries, 2 MiB central directory, 200:1 maximum per-entry expansion, ASCII names up to 100 bytes including any directory slash, and a 30-second processing limit. Empty ZIPs, passwords, split archives, ZIP64 records, archive-wide ZIP comments, unknown central extra fields, unsafe or ambiguous names, links and other special entries are not supported. Stored and deflated files only.

CLI:

    CtxDrop.exe run archive.zip.tar --json example.zip

MCP: call `ctxdrop_run_action` with action `archive.zip.tar` and the ZIP in `paths`.

No TAR is published after a validation error, cancellation, write error, or deadline. The original ZIP is unchanged.
