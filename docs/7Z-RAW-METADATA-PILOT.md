# Narrow 7z extraction research and unconnected contract

Parent source: 62674f5338b2f92a62add9f0fc7ba2e7a03ed1c6.
The archive.extract7z safety hold remains closed. No actual 7z process,
native SDK loading, compiler, installation, extraction, or package release
was performed in this source slice.

## Evidence from the exact version

The local installed 7-Zip files report 26.06, and the accompanying readme and
history identify the November 6, 2026 release. Read-only local hashes:

| File | SHA-256 |
|---|---|
| 7z.exe | dc0493429fe28136fcb177a0e77c9875cbb3b0bff5f2f8eeba4df302e98cef76 |
| 7z.dll | 500db9eb17f3c21b729ba41dd02ecfe1823da05028c7e4ba129084cc74cc364e |
| 7-zip.chm | ead6f6a6b36c7bc39563d9eec1ea76f08c03c3e654e41c5e8804cbda35253b95 |
| License.txt | 519ac0a4bded9c18ea02e0afb71f663d8c47373bd9facd3ac96a79f51d77765d |

These hashes identify local bytes, not independently authenticated upstream
distribution provenance. The installed manual is the CHM file; its content
was not decompressed or opened because the current machine is held for
another qualification job. The primary-source command reference was instead
reviewed from the official [26.06 tag](https://github.com/ip7z/7zip/tree/26.06),
commit d3296e39e1f1f92c7b41c0c3848e65640428d42d.

- [Console Main.cpp](https://github.com/ip7z/7zip/blob/26.06/CPP/7zip/UI/Console/Main.cpp)
  documents stdout extraction, disabling wildcard matching, and stopping
  switch/list-file parsing. The [command parser](https://github.com/ip7z/7zip/blob/26.06/CPP/7zip/UI/Common/ArchiveCommandLine.cpp)
  implements the stop-switch/list-file boundary and wildcard option.
  [ArchiveExtractCallback.cpp](https://github.com/ip7z/7zip/blob/26.06/CPP/7zip/UI/Common/ArchiveExtractCallback.cpp)
  selects a stdout stream rather than a normal file stream in stdout mode.
- This is not sufficient to build a safe CLI extraction route.
  [List.cpp](https://github.com/ip7z/7zip/blob/26.06/CPP/7zip/UI/Console/List.cpp)
  normalizes path values before displaying technical properties.
  [StdOutStream.cpp](https://github.com/ip7z/7zip/blob/26.06/CPP/Common/StdOutStream.cpp)
  replaces carriage returns and newlines with underscores in redirected
  Windows output. Thus technical listing text is lossy, even with UTF-8
  console output. A valid-looking underscore may have originated from an
  unsafe raw name. Neither a stricter text grammar, another delimiter,
  wildcard switches, nor per-member stdout establishes the original name.
  Do not use the technical listing as a security manifest or build a
  normalization workaround.

The local License.txt identifies LGPL as the main license, with additional
BSD and unRAR-restricted portions in the engine DLL; redistribution requires
the applicable license notices and compliance. This proposed work would use
only the 7z format, not RAR. No library was redistributed. Review the exact
upstream release distribution and relevant licensing before shipping an
optional native binding; the local version/hash alone does not establish
publisher identity. No external runtime acquisition is required for this
research.

## Recommended structured metadata and callback route

Prefer the official SDK interface to a console-process workaround. The
exact tag's [IArchive.h](https://github.com/ip7z/7zip/blob/26.06/CPP/7zip/Archive/IArchive.h)
defines IInArchive with Open, GetNumberOfItems, GetProperty,
GetArchiveProperty and indexed Extract. The same header defines
IArchiveGetRawProps and IArchiveExtractCallback; the latter can return an
owned sequential output stream for a requested numerical member index.
[IStream.h](https://github.com/ip7z/7zip/blob/26.06/CPP/7zip/IStream.h)
defines the byte-write and processed-count contract.

Critically, [7zHandler.cpp](https://github.com/ip7z/7zip/blob/26.06/CPP/7zip/Archive/7z/7zHandler.cpp)
implements GetRawProp(kpidPath) from the archive's internal UTF-16 name
buffer, with a reported byte count and UTF-16Z property type. This is a much
stronger candidate raw-name source than normalized console output. The
normal GetProperty path delegates to a different path property method;
do not assume that representation is equivalent to raw bytes.
The handler also exposes typed size, packed size, CRC, attributes,
encryption, anti-item, block and method properties; some may be undefined.
[PropID.h](https://github.com/ip7z/7zip/blob/26.06/CPP/7zip/PropID.h)
enumerates the IDs. Packed size is folder-derived for relevant items,
making solid blocks unsuitable for the initial independent-member pilot.

[DllExports2.cpp](https://github.com/ip7z/7zip/blob/26.06/CPP/7zip/Archive/DllExports2.cpp)
and [7zRegister.cpp](https://github.com/ip7z/7zip/blob/26.06/CPP/7zip/Archive/7z/7zRegister.cpp)
identify the export/factory registration. A future, isolated x64 helper
must qualify the exact DLL, COM-like interface GUIDs, vtable layout,
HRESULTs, pointer sizes, calling convention, property types, allocation
and release rules, BSTR/PROPVARIANT lifetime and callback ownership.
Do not attempt an unverified P/Invoke binding in the UI process. The source
study establishes candidate interfaces, not an ABI or engine proof.

The project already references SharpCompress 0.50.12 for archive context
listings. Its existing context route is not qualified as a complete
raw-name/special-entry manifest or bounded untrusted header decoder. Do not
reuse a display Key as security authority without reviewing that exact
library and validating lossless name/property evidence and resource limits.

### Proposed staged boundary (not implemented)

1. User chooses one ordinary 7z file. Pin the local NTFS source and parent
   handles, deny reparse/offline/remote/protected/hard-linked paths, and
   capture exact source length and SHA-256. Do not pass user filenames or
   destination paths to the codec. A bounded held-source virtual stream
   supplies bytes by offset.
2. Before invoking a codec, validate exact signature at offset zero, version
   0.4, start-header CRC, next-header offset/length/CRC, exact EOF and a
   bounded unencoded next header. The source helper below implements only
   this envelope check. The initial pilot refuses encoded headers because
   Open may otherwise decompress before item count is visible. It also
   refuses SFX, split/trailing archives and unknown versions.
3. Start a separately pinned small isolated helper with no network or arbitrary
   path access, controlled DLL loading, process-tree cancellation and measured
   CPU, memory, time and output limits. Open exactly the 7z codec on the
   already checked stream with no search for embedded archives. Do not
   provide password or volume callbacks. Refuse all unexpected property,
   stream, index, callback or side-effect requests. Verify actual isolation:
   API contracts alone do not confine a decoder's bugs.
4. Request item count before allocating the manifest; bound every property
   before copying from the SDK. Get raw name bytes by index and copy them
   while the archive is still alive. Verify UTF-16 property type/length,
   terminator and strict decoding. Supply all raw flags and metadata facts
   to the pure contract; unknown facts must remain unknown, not default false.
   Require the SDK's complete manifest, one volume, non-solid, unencrypted,
   no anti-item, link, sparse, alternate-stream or unusual attribute semantics.
   For the initial pilot, permit only simple ASCII slash-delimited paths,
   regular files and directories, explicit supported Copy/LZMA/LZMA2 or
   no-stream method, per-member declared bytes, CRC, packed size and a
   bounded known dictionary. Undefined properties fail closed.
5. Present exact validated members, sizes and proposed destination to the
   user; no output before confirmation. Pin an existing local NTFS output
   parent and identity. Create an exclusive owned staging directory and
   only validated ordinary relative paths with create-new semantics.
   Never grant the codec a real path for output. Request extraction by
   exact SDK index; each callback writes only to a bounded owned data
   stream/pipe associated with the approved index. Reject duplicate or
   unexpected indexes and result codes, directory data, links, alternate
   streams and writes beyond the declared member size.
6. The parent copies each member stream with the existing size/CRC verifier,
   checks exact receipt/length/CRC after decoding, requires successful
   operation result, completion and cancellation state, verifies output
   directory identity, regular entry types, exact complete selected manifest,
   no extras, and source identity before one atomic commit. Failed/partial
   staging is untrusted and discarded/quarantined by the owned transaction.
   A CRC is an integrity check, not a cryptographic signature or trust proof.

## Source-only prototype

SevenZipPilotContract.cs is unconnected to ActionRegistry, ProcessRunner or
the SDK. It implements a bounded signature/header envelope check, strict
raw UTF-16Z decoding, synthetic structured manifest validation and a bounded
member byte/CRC copy into a caller-owned empty stream using LegacyZipPayload's
existing verifier. It does not parse the actual full 7z metadata header, prove
the origin of structured facts, open any file, load a DLL, create filesystem
paths, verify process output containment, enforce native decoder limits, bind
source identity or publish anything. Its source-digest field is a contract
for the future held-input producer, not a measured digest. Its immutable
manifest is made from copied scalar/name values. The initial conservative
caps are 64 MiB input, 256 KiB unencoded next header, 64 entries, 16 MiB member
and dictionary, 64 MiB total declared payload and 128:1 member ratio.
Unknown metadata and any name outside the conservative ASCII subset refuse.

Synthetic tests cover envelope/header CRC, unsupported encoded headers,
truncation/offset/EOF, raw control/name errors, collision and path safety,
unknown/special/compression metadata, bound overrun, size and CRC copy,
cancellation and no writing to an occupied staging stream. All 25 focused
contract cases passed at preceding source checkpoint f1e1a13. They are not
equivalent to real 7-Zip behavior, and the gate remains closed. Final
versioned source and native package qualification are still pending.

Exact next proof: obtain a verified upstream package identity matching a
pinned executable/DLL, independently qualify raw-name and typed-property
ABI using synthetic weird names, then qualify a contained helper and its
native index callbacks, bounded stream behavior and no-write boundary in a
disposable offline Windows 11 guest. Reuse the existing transactional
folder publisher; qualify exact success, refusal, failed/canceled output,
no leakage outside staging, and real menu/package paths. If raw property,
attribute/type or containment evidence fails, keep extraction unavailable.
No blanket support for the previous broad archive list.
