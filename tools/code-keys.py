# 設定のコード (TOHL2.) の番号の表 Resources/CodeKeys.bin に、まだ無い設定を足す。前の分は変えない。
# 使い方: Debug 版の命令 codekeys <ファイル> で今の設定の鍵を書き出し (1 行に 1 つ)、
#   python -I tools/code-keys.py <そのファイル> [サイトの codekeys.js]
# 足し忘れてもコードは読める (その設定の分だけ少し長くなる)。形は Modules/SettingsMenu/SettingCode.cs
import base64, os, sys

sys.stdout.reconfigure(encoding="utf-8")
TABLE = os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "Resources", "CodeKeys.bin")
M = 0xFFFFFFFF


def mix(s):
    h = 0x811C9DC5
    b = s.encode("utf-16-le")
    for i in range(0, len(b), 2):
        h = ((h ^ (b[i] | b[i + 1] << 8)) * 0x01000193) & M
    h ^= h >> 16
    h = h * 0x85EBCA6B & M
    h ^= h >> 13
    h = h * 0xC2B2AE35 & M
    return h ^ h >> 16


def read(data):
    out, at = [], 0
    while at + 5 <= len(data):
        n, k, size = data[at] << 8 | data[at + 1], data[at + 2], data[at + 3] << 8 | data[at + 4]
        bits, p, last = "".join(f"{x:08b}" for x in data[at + 5:at + 5 + size]), 0, -1
        for _ in range(n):
            q = bits.index("0", p) - p
            p += q + 1
            last += (q << k | int(bits[p:p + k] or "0", 2)) + 1
            p += k
            out.append(last)
        at += 5 + size
    return out


def block(hashes):
    gaps, last = [], -1
    for h in sorted(hashes):
        gaps.append(h - last - 1)
        last = h
    k = min(range(28), key=lambda k: sum((g >> k) + 1 + k for g in gaps))
    bits = "".join("1" * (g >> k) + "0" + (f"{g & (1 << k) - 1:0{k}b}" if k else "") for g in gaps)
    bits += "0" * (-len(bits) % 8)
    body = bytes(int(bits[i:i + 8], 2) for i in range(0, len(bits), 8))
    return bytes([len(gaps) >> 8, len(gaps) & 255, k, len(body) >> 8, len(body) & 255]) + body


keys = [x for x in open(sys.argv[1], encoding="utf-8-sig").read().splitlines() if x]
data = open(TABLE, "rb").read() if os.path.exists(TABLE) else b""
have, seen, new = set(read(data)), {}, []
for key in dict.fromkeys(keys):
    h = mix(key) >> 4
    if h in seen:
        print(f"[!] 印が重なっています: {key} / {seen[h]} (片方は名前のまま書かれます)")
        continue
    seen[h] = key
    if h not in have:
        new.append(h)
old = len(have)
for i in range(0, len(new), 20000):
    data += block(sorted(new)[i:i + 20000])
assert read(data)[old:] == sorted(new)
open(TABLE, "wb").write(data)
print(f"設定 {len(keys)} 個・表 {old} → {old + len(new)} 個・{len(data)} バイト")
if len(sys.argv) > 2:
    open(sys.argv[2], "w", encoding="utf-8", newline="\n").write("// 設定のコード (TOHL2.) の番号の表。ゲームの Resources/CodeKeys.bin と同じ物 (tools/code-keys.py が書く。手で直さない)\nwindow.TOHL_CODEKEYS = '" + base64.b64encode(data).decode() + "';\n")
