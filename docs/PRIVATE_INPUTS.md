# Private action inputs

Password actions accept `password_file` and `new_password_file` paths, never a plaintext password parameter. The file must exist on a local drive, contain at most 4096 bytes of strict UTF-8 and hold one non-empty line. A UTF-8 BOM and one final CRLF/LF terminator are removed; other spaces are preserved. The selected PDF engine can impose a smaller password byte limit.

The parameter metadata marks private fields with `sensitive: true`. Editors start those fields empty and mask their contents. Browse chooses the private file for this run. The application does not copy that file or add its path to presets, last-used values, history parameters or a persistent resume queue. CLI/MCP result parameter fields use `[redacted]`. Diagnostics and operation errors redact private values within the owning run.

Sensitive runs are not queued for automatic recovery. History records only the action/file outcome and explicitly marks that private input is required. Retry is disabled; start the action again and choose the private file. Existing source files and private input files remain owned by the user. Delete the private file yourself when it is no longer needed.

The reader briefly creates a managed string for the engine. Disposing its wrapper clears the reference; .NET strings cannot be guaranteed to be wiped from process memory. This feature prevents application persistence and diagnostic disclosure; it is not secure memory isolation.

External packs can opt into the same policy with `ParamDef.Sensitive`. The original constructor and deconstruction signatures remain available for existing compiled packs. Packs remain trusted executable .NET code and can bypass application APIs; the metadata is not a sandbox.
