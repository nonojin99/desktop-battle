#!/usr/bin/env python3
"""
Verify a Windows x64 GUI PE executable produced by `dotnet publish`.

Checks:
  - File exists and is within expected single-file size bounds (default: 20 MB .. 100 MB)
  - Valid MZ DOS header + PE\\0\\0 signature
  - COFF Machine == 0x8664 (AMD64 / x86-64)
  - OptionalHeader Magic == 0x20B (PE32+)
  - OptionalHeader Subsystem == 2 (IMAGE_SUBSYSTEM_WINDOWS_GUI — no console prompt window)
"""

from __future__ import annotations

import argparse
import os
import struct
import sys
from pathlib import Path

IMAGE_FILE_MACHINE_AMD64 = 0x8664
IMAGE_NT_OPTIONAL_HDR64_MAGIC = 0x020B
IMAGE_SUBSYSTEM_WINDOWS_GUI = 2

SUBSYSTEM_NAMES = {
    0: "UNKNOWN",
    1: "NATIVE",
    2: "WINDOWS_GUI",
    3: "WINDOWS_CUI (console!)",
    5: "OS2_CUI",
    7: "POSIX_CUI",
    9: "WINDOWS_CE_GUI",
    10: "EFI_APPLICATION",
    16: "WINDOWS_BOOT_APPLICATION",
}


def verify_pe(
    exe_path: Path,
    min_mb: float = 20.0,
    max_mb: float = 100.0,
    allow_small: bool = False,
) -> tuple[bool, list[str], dict[str, object]]:
    errors: list[str] = []
    info: dict[str, object] = {"path": str(exe_path)}

    if not exe_path.is_file():
        return False, [f"File does not exist or is not a regular file: {exe_path}"], info

    size_bytes = exe_path.stat().st_size
    size_mb = size_bytes / (1024 * 1024)
    info["size_bytes"] = size_bytes
    info["size_mb"] = round(size_mb, 2)

    if not allow_small and size_mb < min_mb:
        errors.append(f"File too small: {size_mb:.2f} MB < {min_mb:.2f} MB minimum")
    if size_mb > max_mb:
        errors.append(f"File too large: {size_mb:.2f} MB > {max_mb:.2f} MB maximum")

    with exe_path.open("rb") as f:
        dos_header = f.read(64)
        if len(dos_header) < 64:
            errors.append("File truncated before end of DOS header (64 bytes)")
            return False, errors, info

        if dos_header[0:2] != b"MZ":
            errors.append(f"Invalid DOS magic: {dos_header[0:2]!r} (expected b'MZ')")
            return False, errors, info

        (pe_offset,) = struct.unpack_from("<I", dos_header, 0x3C)
        info["pe_offset"] = pe_offset

        if pe_offset + 24 + 72 > size_bytes:
            errors.append(
                f"PE header offset 0x{pe_offset:X} is out of file bounds ({size_bytes} bytes)"
            )
            return False, errors, info

        f.seek(pe_offset)
        pe_sig = f.read(4)
        if pe_sig != b"PE\x00\x00":
            errors.append(f"Invalid PE signature at 0x{pe_offset:X}: {pe_sig!r} (expected b'PE\\x00\\x00')")
            return False, errors, info

        coff_header = f.read(20)
        machine, num_sections, _ts, _sym_ptr, _num_syms, opt_size, characteristics = struct.unpack(
            "<HHIIIHH", coff_header
        )
        info["machine"] = f"0x{machine:04X}"
        info["sections"] = num_sections
        info["optional_header_size"] = opt_size
        info["characteristics"] = f"0x{characteristics:04X}"

        if machine != IMAGE_FILE_MACHINE_AMD64:
            errors.append(
                f"Unexpected Machine: 0x{machine:04X} (expected 0x{IMAGE_FILE_MACHINE_AMD64:04X} AMD64)"
            )

        if opt_size < 72:
            errors.append(f"OptionalHeader too small: {opt_size} bytes (need >= 72)")
            return False, errors, info

        opt_header = f.read(opt_size)
        if len(opt_header) < 72:
            errors.append("File truncated inside OptionalHeader")
            return False, errors, info

        (magic,) = struct.unpack_from("<H", opt_header, 0)
        (subsystem,) = struct.unpack_from("<H", opt_header, 68)
        info["magic"] = f"0x{magic:04X}"
        info["subsystem"] = subsystem
        info["subsystem_name"] = SUBSYSTEM_NAMES.get(subsystem, f"UNKNOWN({subsystem})")

        if magic != IMAGE_NT_OPTIONAL_HDR64_MAGIC:
            errors.append(
                f"Unexpected OptionalHeader Magic: 0x{magic:04X} "
                f"(expected 0x{IMAGE_NT_OPTIONAL_HDR64_MAGIC:04X} PE32+)"
            )

        if subsystem != IMAGE_SUBSYSTEM_WINDOWS_GUI:
            errors.append(
                f"Unexpected Subsystem: {subsystem} ({info['subsystem_name']}) — "
                f"expected {IMAGE_SUBSYSTEM_WINDOWS_GUI} (IMAGE_SUBSYSTEM_WINDOWS_GUI, no console window)"
            )

    return len(errors) == 0, errors, info


def main(argv: list[str] | None = None) -> int:
    parser = argparse.ArgumentParser(
        description="Verify Windows x64 GUI PE executable headers and size."
    )
    parser.add_argument("exe", type=Path, help="Path to the .exe file to verify")
    parser.add_argument(
        "--min-mb",
        type=float,
        default=20.0,
        help="Minimum expected size in MB (default: 20.0)",
    )
    parser.add_argument(
        "--max-mb",
        type=float,
        default=100.0,
        help="Maximum expected size in MB (default: 100.0)",
    )
    parser.add_argument(
        "--allow-small",
        action="store_true",
        help="Skip minimum size check (useful for testing synthetic PE stubs)",
    )
    args = parser.parse_args(argv)

    ok, errors, info = verify_pe(
        args.exe,
        min_mb=args.min_mb,
        max_mb=args.max_mb,
        allow_small=args.allow_small,
    )

    if ok:
        print(
            f"[PASS] PE verified: {info['path']}\n"
            f"       Size      : {info['size_mb']:.2f} MB ({info['size_bytes']} bytes)\n"
            f"       Machine   : {info['machine']} (AMD64 / x86-64)\n"
            f"       Magic     : {info['magic']} (PE32+)\n"
            f"       Subsystem : {info['subsystem']} ({info['subsystem_name']})"
        )
        return 0

    print(f"[FAIL] PE verification failed for {info['path']}:", file=sys.stderr)
    for err in errors:
        print(f"  - {err}", file=sys.stderr)
    return 1


if __name__ == "__main__":
    sys.exit(main())
