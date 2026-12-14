"""
Read constant-buffer layouts out of the compiled SPIR-V.

The Frame constant buffer is ~120 fields across seven nested structs. Hand
counting its byte offsets would be a transcription exercise with a silent
failure mode: a field one slot out does not crash, it just renders something
subtly wrong, which is the exact class of bug this harness exists to kill.

So the offsets are not typed. They are read back from the module the GPU is
about to run, which means they are right by construction and stay right when
Keen changes Frame.hlsli.
"""
import re, subprocess, numpy as np

NUM = {"float": ("f4", 4), "int": ("i4", 4), "uint": ("u4", 4), "bool": ("u4", 4)}


class Layout(object):
    def __init__(self, fields, size):
        self.fields = fields          # "a.b.c" -> (offset, nptype, count, stride)
        self.size = size

    def blank(self):
        return bytearray(self.size)

    def set(self, buf, path, value):
        if path not in self.fields:
            raise KeyError("no such constant: %s" % path)
        off, dt, count, stride = self.fields[path]
        a = np.asarray(value, dtype=dt).ravel()
        if a.size != count:
            raise ValueError("%s wants %d values, got %d" % (path, count, a.size))
        if stride and count > 4:        # matrix: rows padded to 16 bytes
            rows = count // 4
            for r in range(rows):
                raw = a[r * 4:(r + 1) * 4].tobytes()
                buf[off + r * stride: off + r * stride + len(raw)] = raw
        else:
            raw = a.tobytes()
            buf[off:off + len(raw)] = raw
        return buf

    def names(self, prefix=""):
        return sorted(k for k in self.fields if k.startswith(prefix))


def parse(spv_path):
    """Returns {block_name: Layout} for every uniform block in the module."""
    txt = subprocess.run(["spirv-dis", "--no-color", spv_path],
                         capture_output=True, text=True, check=True).stdout
    names, mnames, moffsets, mstrides = {}, {}, {}, {}
    types, decor_block, var_types = {}, set(), {}
    for line in txt.splitlines():
        line = line.strip()
        m = re.match(r'(%\w+) = OpName (%?\w+)? ?"([^"]*)"', line)
        if m and line.startswith("OpName") is False:
            pass
        m = re.match(r'OpName (%\w+) "([^"]*)"', line)
        if m:
            names[m.group(1)] = m.group(2); continue
        m = re.match(r'OpMemberName (%\w+) (\d+) "([^"]*)"', line)
        if m:
            mnames.setdefault(m.group(1), {})[int(m.group(2))] = m.group(3); continue
        m = re.match(r'OpMemberDecorate (%\w+) (\d+) Offset (\d+)', line)
        if m:
            moffsets.setdefault(m.group(1), {})[int(m.group(2))] = int(m.group(3)); continue
        m = re.match(r'OpMemberDecorate (%\w+) (\d+) MatrixStride (\d+)', line)
        if m:
            mstrides.setdefault(m.group(1), {})[int(m.group(2))] = int(m.group(3)); continue
        m = re.match(r'OpDecorate (%\w+) Block', line)
        if m:
            decor_block.add(m.group(1)); continue
        m = re.match(r'(%\w+) = OpType(\w+)(.*)', line)
        if m:
            types[m.group(1)] = (m.group(2), m.group(3).strip()); continue
        m = re.match(r'(%\w+) = OpVariable (%\w+) Uniform', line)
        if m:
            var_types[m.group(1)] = m.group(2); continue

    def describe(tid):
        """-> (kind, nptype, count, stride) for scalars/vectors/matrices."""
        kind, rest = types[tid]
        if kind == "Float":
            return ("num", "f4", 1, 0)
        if kind == "Int":
            return ("num", "i4" if rest.endswith("1") else "u4", 1, 0)
        if kind == "Bool":
            return ("num", "u4", 1, 0)
        if kind == "Vector":
            comp, n = rest.split()
            _, dt, _, _ = describe(comp)
            return ("num", dt, int(n), 0)
        if kind == "Matrix":
            col, n = rest.split()
            _, dt, cn, _ = describe(col)
            return ("mat", dt, int(n) * cn, 16)
        if kind == "Array":
            return ("array", None, 0, 0)
        if kind == "Struct":
            return ("struct", None, 0, 0)
        return (kind.lower(), None, 0, 0)

    def walk(tid, base, prefix, out):
        kind, rest = types[tid]
        if kind != "Struct":
            return
        members = rest.split()
        for i, mt in enumerate(members):
            off = moffsets.get(tid, {}).get(i)
            if off is None:
                continue
            nm = mnames.get(tid, {}).get(i, "m%d" % i)
            path = prefix + nm
            k, dt, count, stride = describe(mt)
            if k == "struct":
                walk(mt, base + off, path + ".", out)
            elif k == "mat":
                out[path] = (base + off, dt, count,
                             mstrides.get(tid, {}).get(i, stride))
            elif k == "num":
                out[path] = (base + off, dt, count, 0)
            # arrays are addressed by their own element offsets; left out
            # deliberately rather than guessed at.

    blocks = {}
    for vid, ptr in var_types.items():
        # OpTypePointer Uniform %struct
        pk, prest = types.get(ptr, ("", ""))
        if pk != "Pointer":
            continue
        sid = prest.split()[-1]
        if sid not in decor_block:
            continue
        fields = {}
        walk(sid, 0, "", fields)
        if not fields:
            continue
        size = max(off + np.dtype(dt).itemsize * c for off, dt, c, _ in fields.values())
        blocks[names.get(vid) or names.get(sid) or vid] = Layout(fields, (size + 15) // 16 * 16)
    return blocks


if __name__ == "__main__":
    import sys
    for name, lay in parse(sys.argv[1]).items():
        print("block %-20s %5d bytes, %d fields" % (name, lay.size, len(lay.fields)))
        for f in lay.names()[:int(sys.argv[2]) if len(sys.argv) > 2 else 8]:
            o, dt, c, s = lay.fields[f]
            print("    %-52s off %5d  %s x%d" % (f, o, dt, c))
