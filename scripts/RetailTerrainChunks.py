"""Read bounded Mainline ADT chunk and layer data without executing source content."""
import collections
import struct


def visual_only(data):
    """Recognize only simple, self-contained Mainline decorations with no collision."""
    if len(data) < 312 or data[:4] != b'MD21' or data[8:12] != b'MD20':
        return False
    size, = struct.unpack_from('<I', data, 4)
    if size < 304 or size+8 > len(data):
        return False
    version, length, offset, flags = struct.unpack_from('<4I', data, 12)
    if version == 272 and flags == 0x80:
        modern = False
    elif version == 274 and flags in (0x2080, 0x202080, 0x242080):
        modern = True
    else:
        return False
    # Some newer models omit the name entirely. Never treat a broken
    # name pointer as an absent string.
    if not (modern and length == offset == 0):
        if not 1 < length <= 512 or offset < 304 or offset+length > size or data[7+offset+length]:
            return False
    # The inverted empty box occurs in Mainline 274. Require a zero
    # radius and empty triangle, vertex and normal tables in either layout.
    if any(data[8+212:8+240]):
        return False
    bounds = data[8+188:8+212]
    if any(bounds) and not (modern and flags != 0x2080 and
            bounds == struct.pack('<6f', 1e7, 1e7, 1e7, -1e7, -1e7, -1e7)):
        return False
    # Accept only reviewed skin, texture and detail tables. In particular
    # physics, collision, duplicate and unknown chunks keep the blocker.
    required = {b'SFID', b'TXID'}
    if modern and flags != 0x2080:
        required.add(b'TXAC')
    remaining = required.copy()
    if modern:
        remaining.add(b'TXAC')
        if flags != 0x2080:
            remaining.add(b'LDV1')
    pos = size+8
    while pos < len(data):
        if pos+8 > len(data):
            return False
        code, count = struct.unpack_from('<4sI', data, pos)
        if code not in remaining or not count or pos+8+count > len(data):
            return False
        if code == b'LDV1':
            if count != 16:
                return False
        elif count % (2 if code == b'TXAC' else 4):
            return False
        remaining.remove(code)
        pos += 8+count
    return required.isdisjoint(remaining)


def holes_mask(mc):
    if struct.unpack_from("<I", mc)[0] & 0x10000:
        mask = int.from_bytes(mc[20:28], "little")
    else:
        holes = int.from_bytes(mc[60:62], "little")
        mask = 0
        while holes:
            bit = holes & -holes
            row, col = divmod(bit.bit_length()-1, 4)
            mask |= 0x303 << (16*row + 2*col)
            holes ^= bit
    return mask


def excluded_cells(mc, water, index):
    """Return one bit per unavailable ADT square, in row-major order."""
    full = (1 << 64) - 1
    if not 0 <= index < 256 or len(mc) < 128 or len(water) < 256 * 12:
        raise ValueError("Incomplete terrain masks")
    mask = holes_mask(mc)

    start, layers = struct.unpack_from("<II", water, index*12)
    if not layers:
        return mask
    if start < 3072 or layers > 64 or start + layers*24 > len(water):
        return full
    for pos in range(start, start+layers*24, 24):
        fmt, x, y, width, height, offset = struct.unpack_from("<H8x4BI", water, pos+2)
        if fmt >= 42:
            x, y, width, height = 0, 0, 8, 8
        if not width or not height or x+width > 8 or y+height > 8:
            return full
        size = (width*height+7)//8
        if offset and (offset < 3072 or offset+size > len(water)):
            return full
        bits = int.from_bytes(water[offset:offset+size], "little") if offset else full
        if not bits & ((1 << (width*height))-1):
            return full
        for row in range(height):
            mask |= (bits & ((1 << width)-1)) << ((y+row)*8+x)
            bits >>= width
    return mask


def swim_cells(mc, water, index, objects):
    """Single confirmed water surface, excluding holes and deep cells."""
    import math
    start, count, attrs = struct.unpack_from("<III",water,index*12)
    if count != 1 or min(start,attrs) < 3072 or start+24 > len(water) or attrs+16 > len(water):
        return
    kind,obj,low,high,_,_,_,_,mask,vertices = struct.unpack_from("<HHff4BII",water,start)
    ocean = kind == 2 and obj == 42
    if (objects.get(obj) != kind or not -100000 < low <= high < 100000
            or ocean and (low != 0 or high != 0)
            or vertices < 3072 or vertices+(81 if ocean else 405) > len(water)
            or mask and (mask < 3072 or mask+8 > len(water))):
        return
    bits = struct.unpack_from("<Q",water,mask)[0] if mask else (1<<64)-1
    bits &= ~(holes_mask(mc) | struct.unpack_from("<Q",water,attrs+8)[0])
    # Mainline type 2 uses depth bytes at sea level, never float heights.
    levels = None if ocean else struct.unpack_from("<81f",water,vertices)
    while bits:
        bit = bits & -bits
        y,x = divmod(bit.bit_length()-1,8)
        bits ^= bit
        if ocean:
            yield y,x,0.0
            continue
        i = y*9+x
        corners = (levels[i],levels[i+1],levels[i+9],levels[i+10])
        if (all(math.isfinite(z) and low <= z <= high for z in corners)
                and max(corners)-min(corners) <= 0.5):
            yield y,x,sum(corners)/4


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

