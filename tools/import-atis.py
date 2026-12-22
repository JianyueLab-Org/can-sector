"""把 vATIS 格式的通波配置转成 ATIS for CAN 用的 ATIS/ATIS - <情报区>.json。

    python -X utf8 tools/import-atis.py <vatis 目录>    # 其下 PRC、JPN 等子目录里的 “vATIS Profile - <情报区>.json”

只改两处：语音换成 CAN TTS 的 Huge Harry；CAN TTS 不展开缩写，读音写进每个电台的缩写表（文字通波不变）。
"""
import json
import sys
from pathlib import Path

OUT = Path(__file__).resolve().parents[1] / "ATIS"
SPOKEN = {"EXP": "EXPECT", "APCH": "APPROACH", "LDG": "LANDING", "FREQ": "FREQUENCY", "FM": "FROM",
          "APP": "APPROACH", "RDR": "RADAR", "ILS": "I L S", "RNP": "R N P", "LDA": "L D A", "VOR": "V O R",
          "DME": "D M E"}

for path in sorted(Path(sys.argv[1]).glob("*/vATIS Profile - *.json")):
    profile = json.loads(path.read_text(encoding="utf-8"))
    for station in profile["stations"]:
        station["atisVoice"]["voice"] = "Huge Harry"
        known = {c["variableName"] for c in station["contractions"]}
        station["contractions"] += [{"variableName": k, "text": k, "voice": v} for k, v in SPOKEN.items() if k not in known]
    OUT.mkdir(exist_ok=True)
    target = OUT / path.name.removeprefix("v").replace("ATIS Profile", "ATIS")
    target.write_text(json.dumps(profile, ensure_ascii=False, indent=2) + "\n", encoding="utf-8", newline="\n")
    print(target.name, len(profile["stations"]))
