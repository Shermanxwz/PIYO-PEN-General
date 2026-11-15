#!/usr/bin/env python3
"""Convert one supported PIYO BNL to BXL, retaining the source unchanged.

Independent implementation of the publicly served Xiaodiandu conversion rule.
This script modifies only a newly created output file; it never flashes a pen.
"""
import argparse
import hashlib
import json
import pathlib
import struct

SIGNATURE = bytes.fromhex(
    "c3e8efedf0f4e5e3e87f7f7f7f7f7f7f323032313038313656332e352e302020"
)
VERSIONS = {b"20210926Ver03", b"20220913Ver04", b"20251224Ver09"}
MASK = 0xFFFFFFFF
ADDITION = 0x3523EB8A


def special_xor(byte, key):
    return byte if byte in (0, 255, key, 255 ^ key) else byte ^ key


def encode_word(word, key):
    value = 0
    for shift in (0, 8, 16, 24):
        byte = (word >> shift) & 255
        byte = (special_xor(special_xor(byte, key), 68) + 2) & 255
        value |= byte << shift
    return (value + ADDITION) & MASK


def inspect(data):
    if len(data) < 512 or len(data) % 512:
        raise ValueError("Incomplete input: length must be a positive multiple of 512")
    if data[448:480] != SIGNATURE:
        raise ValueError("Unsupported header signature")
    version = data[480:493]
    if version not in VERSIONS or data[493:496] != b"\xff\xff\xff":
        raise ValueError("Unsupported header version")
    word0, = struct.unpack_from("<I", data, 0)
    low = special_xor((((word0 - ADDITION) & 255) - 2) & 255, 68)
    candidates = [0, 223, 32] if low == 223 else [223 ^ low]
    candidates = [key for key in candidates if encode_word(0x1F1F1FDF, key) == word0]
    if len(candidates) != 1:
        raise ValueError("Header key could not be identified unambiguously")
    key = candidates[0]
    mode_word, = struct.unpack_from("<I", data, 184)
    if mode_word == encode_word(0x1FF33F3F, key):
        kind = "bxl"
    elif mode_word == encode_word(0xFFFEFF3F, key):
        kind = "bnl"
    else:
        raise ValueError("Unexpected mode word")
    if kind == "bnl" and key == 81:
        raise ValueError("BNL parameter 81 is excluded by the upstream converter")
    return {"kind": kind, "parameter": key, "version": version.decode("ascii")}


def digest(data):
    return hashlib.sha256(data).hexdigest()


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("source", type=pathlib.Path)
    parser.add_argument("output", type=pathlib.Path)
    parser.add_argument("--reference", type=pathlib.Path)
    parser.add_argument("--report", type=pathlib.Path)
    args = parser.parse_args()
    if args.source.suffix.lower() not in (".bnl", ".bxl"):
        raise ValueError("Input filename must end in .bnl or .bxl")
    if args.output.suffix.lower() != ".bxl":
        raise ValueError("Output filename must end in .bxl")
    if args.source.resolve() == args.output.resolve():
        raise ValueError("Input and output must be separate files")
    original = args.source.read_bytes()
    metadata = inspect(original)
    converted = bytearray(original)
    struct.pack_into("<I", converted, 184, encode_word(0x1FF33F3F, metadata["parameter"]))
    converted = bytes(converted)
    output_metadata = inspect(converted)
    assert output_metadata["kind"] == "bxl"
    assert original[:184] == converted[:184] and original[188:] == converted[188:]
    # Exclusive creation: an existing result is never overwritten.
    with args.output.open("xb") as stream:
        stream.write(converted)
    written = args.output.read_bytes()
    assert written == converted, "Output readback mismatch"
    assert digest(args.source.read_bytes()) == digest(original), "Source changed"
    result = {
        "source": str(args.source), "output": str(args.output),
        "bytes": len(original), "input_metadata": metadata,
        "output_metadata": output_metadata,
        "source_sha256": digest(original), "output_sha256": digest(converted),
        "changed_offsets": [index for index in range(184, 188) if original[index] != converted[index]],
        "unchanged_outside_mode_word": True,
        "source_preserved": True, "output_readback_verified": True,
    }
    if args.reference:
        reference = args.reference.read_bytes()
        result.update(reference=str(args.reference), reference_sha256=digest(reference),
                      reference_bytes=len(reference), matches_reference=reference == converted)
    text = json.dumps(result, ensure_ascii=False, indent=2)
    if args.report:
        with args.report.open("x", encoding="utf-8") as stream:
            stream.write(text + "\n")
    print(text)


if __name__ == "__main__":
    main()
