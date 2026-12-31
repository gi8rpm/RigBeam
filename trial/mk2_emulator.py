"""Emulates the CI-V side of an IC-7300MK2 (address B6h), from Icom's IC-7300MK2 CI-V reference guide.
Echo back starts OFF and transceive ON, as from the factory. usage: mk2_emulator.py COMPORT"""
import serial, sys, time
p = serial.Serial(sys.argv[1], 115200, timeout=0.05)
menu = {0x92: 0, 0x89: 1, 0x71: 0, 0x53: 2}          # echo A, transceive, USB AF SQL, notch switch
freq, other, mode, tx, split = 14074000, 7074000, [1, 1, 1], 0, 0
bcd = lambda f: bytes(int(("%010d" % f)[8 - 2 * i:10 - 2 * i], 16) for i in range(5))
unbcd = lambda b: int("".join("%02x" % x for x in reversed(b)))
OK, NG = b"\xfb", b"\xfa"
def answer(c):
    global freq, other, mode, tx, split
    n = len(c)
    if c[0] == 0x03: return b"\x03" + bcd(freq)
    if c[0] == 0x04: return bytes([4, mode[0], mode[2]])
    if c[0] == 0x25 and n == 2 and c[1] < 2: return c + bcd(other if c[1] else freq)
    if c[0] == 0x25 and n == 7:
        if c[1]: other = unbcd(c[2:])
        else: freq = unbcd(c[2:])
        return OK
    if c[0] == 0x26 and n == 2: return c + bytes(mode)
    if c[0] == 0x26 and n > 2: mode[:n - 2] = list(c[2:5]); print("SET mode", mode, flush=True); return OK
    if c == b"\x14\x09": return c + b"\x01\x28"
    if c == b"\x1c\x00": return c + bytes([tx])
    if c[:2] == b"\x1c\x00": tx = c[2]; print("TX" if tx else "RX", flush=True); return OK
    if c == b"\x0f": return c + bytes([split])
    if c[0] == 0x0f: split = c[1]; return OK
    if c[0] == 0x07: return OK                       # selects VFO mode or a VFO; gives no status
    if c[0] == 0x21 and n == 2 and c[1] in (1, 2): return c + b"\0"
    if c[:3] == b"\x1a\x05\x00" and n == 5 and c[3] != 0x75:
        menu[c[3]] = c[4]; print("SET menu 00%02x = %02x" % (c[3], c[4]), flush=True); return OK
    print("REFUSED", c.hex(), flush=True); return NG  # 0075 needs two data bytes on the MK2
buf = b""
while True:
    buf += p.read(256)
    while b"\xfd" in buf:
        f, buf = buf.split(b"\xfd", 1)
        i = f.rfind(b"\xfe\xfe")
        if i < 0 or f[i + 2:i + 4] != b"\xb6\xe0": continue
        f = f[i:]
        out = (f + b"\xfd") if menu[0x92] else b""
        p.write(out + b"\xfe\xfe\xe0\xb6" + answer(f[4:]) + b"\xfd")
