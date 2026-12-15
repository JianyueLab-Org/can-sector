# 进程单无线电呼号（CAN 插件）

进程单项 `STRIPCALLSIGN_TELEPHONY`：航空公司无线电呼号，有中文的写成 `AIR CHINA/国航`，只有英文的写 `LUFTHANSA`。按呼号前三个字母（后接数字）查表，查不到的留空。

呼号表不随插件分发：在 设置 → 进程单呼号表… 选本机的航空公司表（制表符分隔：ICAO、名称、无线电呼号、国家，呼号写成“英文/中文”，GBK 或 UTF-8，如 EuroScope 扇区包的 `ICAO_Airlines.txt`）。路径存在客户端数据目录 `StripCallsign\settings.txt`；也可以把 `ICAO_Airlines.txt` 放在插件目录。
