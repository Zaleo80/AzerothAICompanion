"""Read bounded Mainline ADT chunk and layer data without executing source content."""
import collections
import struct


def chunks(data):
    pos = 0
    result = collections.defaultdict(list)
    while pos < len(data):
        code, size = struct.unpack_from('<4sI', data, pos)
        pos += 8
        if pos + size > len(data):
            raise ValueError('Truncated terrain chunk')
        result[code[::-1].decode()].append(data[pos:pos+size])
        pos += size
    return result

def alpha(data, compressed):
    if not compressed:
        if len(data) < 4096:
            raise ValueError('Missing high resolution alpha')
        return data[:4096]
    out = bytearray()
    pos = 0
    while len(out) < 4096:
        code = data[pos]
        count = code & 127
        if count == 0:
            raise ValueError('Invalid alpha run')
        pos += 1
        if code & 128:
            out.extend([data[pos]] * count)
            pos += 1
        else:
            out.extend(data[pos:pos+count])
            pos += count
    if len(out) != 4096:
        raise ValueError('Invalid alpha size')
    return out

