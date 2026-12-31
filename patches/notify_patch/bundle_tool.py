# -*- coding: utf-8 -*-
"""Extract or replace one or more assembly members in a .NET v6 single-file bundle."""
import argparse
import hashlib
from pathlib import Path
import struct
import zlib

SIGNATURE = bytes.fromhex("8b1202b96a612038727b930214d7a03213f5b9e6efae3318ee3b2dce24b36aae")


def varint(b, pos):
    n = 0
    for shift in range(0, 35, 7):
        c = b[pos]
        n |= (c & 127) << shift
        pos += 1
        if c < 128:
            return n, pos
    raise ValueError("bad bundle string length")


def manifest(b):
    tag = b.index(SIGNATURE)
    start, = struct.unpack_from("<Q", b, tag - 8)
    version, minor, count = struct.unpack_from("<III", b, start)
    if (version, minor) != (6, 0):
        raise ValueError(f"not a v6 bundle: {version}.{minor}")
    n, pos = varint(b, start + 12)
    pos += n + 40
    members = {}
    for _ in range(count):
        entry = pos
        off, size, compressed, kind = struct.unpack_from("<qqqB", b, pos)
        n, pos = varint(b, pos + 25)
        name = b[pos:pos + n].decode("utf-8")
        pos += n
        if name in members or min(off, size, compressed) < 0 or off + (compressed or size) > start:
            raise ValueError("invalid member: " + name)
        members[name] = (entry, off, size, compressed, kind)
    if pos != len(b):
        raise ValueError(f"unexpected bundle trailer: {pos} != {len(b)}")
    return tag, start, members


def unpack(b, member):
    _, off, size, csize, _ = member
    blob = b[off:off + (csize or size)]
    raw = zlib.decompress(blob, -15) if csize else blob
    if len(raw) != size:
        raise ValueError(f"invalid member size: {len(raw)} != {size}")
    return raw


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("exe", type=Path)
    ap.add_argument("output", type=Path)
    ap.add_argument("--replace", type=Path, action="append", help="assembly path(s) to replace by filename")
    args = ap.parse_args()

    data = args.exe.read_bytes()
    tag, start, members = manifest(data)

    if not args.replace:
        for name, member in members.items():
            dest = (args.output / name).resolve()
            if not str(dest).startswith(str(args.output.resolve())):
                raise ValueError("invalid bundle path: " + name)
            dest.parent.mkdir(parents=True, exist_ok=True)
            dest.write_bytes(unpack(data, member))
        print(f"unpacked {len(members)} members -> {args.output}")
        return

    if args.exe.resolve() == args.output.resolve():
        raise ValueError("refusing to overwrite input exe directly")
    if args.output.exists():
        args.output.unlink()

    replacements = {}
    appended = bytearray()
    updates = {}
    for rp in args.replace:
        name = rp.name
        if name not in members:
            raise KeyError(f"member not found in bundle: {name}")
        entry, _, _, _, kind = members[name]
        if kind != 1:
            raise ValueError(f"member is not an assembly (kind={kind}): {name}")
        raw = rp.read_bytes()
        comp = zlib.compressobj(6, wbits=-15)
        blob = comp.compress(raw) + comp.flush()
        new_off = start + len(appended)
        appended += blob
        replacements[name] = raw
        updates[name] = (entry, new_off, len(raw), len(blob))

    delta = len(appended)
    out = bytearray(data[:start] + appended + data[start:])
    struct.pack_into("<Q", out, tag - 8, start + delta)
    for name, (entry, new_off, raw_len, blob_len) in updates.items():
        struct.pack_into("<qqq", out, entry + delta, new_off, raw_len, blob_len)

    _, _, after = manifest(out)
    if set(after.keys()) != set(members.keys()):
        raise ValueError("member set mismatch after replace")
    for name, raw in replacements.items():
        if unpack(out, after[name]) != raw:
            raise ValueError(f"replacement verification failed: {name}")
        print(f"replaced {name:24s} raw_len={len(raw)} sha256={hashlib.sha256(raw).hexdigest()}")
    for other in members.keys() - set(replacements.keys()):
        if members[other][1:] != after[other][1:]:
            raise ValueError(f"unrelated member changed: {other}")

    with args.output.open("xb") as f:
        f.write(out)
    print(f"wrote {args.output} size={len(out)} count={len(after)} sha256={hashlib.sha256(out).hexdigest()}")


if __name__ == "__main__":
    main()
