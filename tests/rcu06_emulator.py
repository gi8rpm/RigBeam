#!/usr/bin/env python3
"""Stand-alone RCU-06 emulator on a pseudo serial port, written from Ultrabeam's USB port description V1.2 and
independent of RigBeam's own code. usage: rcu06_emulator.py LINK_PATH [drop_every_n]"""
import os, pty, sys, time, tty
STX, ETX, DLE = 0xF5, 0xFA, 0xF6
link = sys.argv[1]; drop = int(sys.argv[2]) if len(sys.argv) > 2 else 0
m, s = pty.openpty(); tty.setraw(s)
if os.path.islink(link): os.unlink(link)
os.symlink(os.ttyname(s), link)
freq, direction, last, until, count, runs = 14150, 0, None, 0.0, 0, 0
BANDS = (7000, 10100, 14000, 18068, 21000, 24890, 28000, 50000)
band = lambda: max(0, sum(freq >= b for b in BANDS) - 1)
custom = {}
standard = lambda e: 142500000 // freq * (100 - 4 * e) // 100 if freq and e < 3 else 0
length = lambda e: standard(e) + custom.get((freq // 1000, direction, e), 0)
def checksum(bs):
    c = 0x55
    for b in bs: c = ((c ^ b) + 1) & 0xFF
    return c
def frame(bs):
    out = bytearray([STX])
    for b in bytes(bs) + bytes([checksum(bs)]): out += bytes([DLE, b & 0x7F]) if b in (STX, ETX, DLE) else bytes([b])
    return bytes(out + bytes([ETX]))
buf, inside, esc = bytearray(), False, False
while True:
    for b in os.read(m, 256):
        if b == STX: buf, inside, esc = bytearray(), True, False; continue
        if not inside: continue
        if b == DLE: esc = True; continue
        if b != ETX: buf.append(b | 0x80 if esc else b); esc = False; continue
        inside = False
        if len(buf) < 3 or checksum(buf) != 1: print("BAD FRAME", buf.hex(), flush=True); continue
        seq, com, data = buf[0], buf[1], buf[2:-1]
        code, reply, moving = 0, b"", time.time() < until
        if not (seq > 127 and seq == last):
            if com == 1: reply = bytes([42, 4, 0, freq & 255, freq >> 8, band(), direction, 0, 0, 7 if moving else 0, 6, 54])
            elif com == 2: until, freq = time.time() + 2, 0; runs += 1; print("RETRACT", flush=True)
            elif com == 3:
                f = data[0] | data[1] << 8
                if not 6000 <= f <= 54000: code = 2
                else:
                    freq = f; until = time.time() + 2; runs += 1
                    if len(data) == 3 and data[2] < 3: direction = data[2]
                    print("MOVE", freq, direction, "seq", seq, flush=True)
            elif com == 9: reply = b"".join(length(e).to_bytes(2, "little") for e in range(6))
            elif com == 12:
                e, mm = data[0], data[2] | data[3] << 8
                if len(data) != 4 or data[1] != 0 or e > 5 or not length(e) or abs(mm - standard(e)) > 300: code = 2
                else: custom[freq // 1000, direction, e] = mm - standard(e); until = time.time() + 1; print("LENGTH", freq, direction, "element", e, mm, flush=True)
            elif com == 10: reply = bytes([200, 0, int(max(0, 1 - (until - time.time()) / 2) * 60), 0]) if moving else bytes(4)
            else: code = 1; print("UNEXPECTED COMMAND", com, flush=True)
        else: print("repeat ignored, seq", seq, flush=True)
        last = seq; count += 1
        if drop and count % drop == 0: print("reply dropped, com", com, flush=True); continue
        os.write(m, frame(bytes([seq, code]) + reply))
