# Guns of Succubus 2 优化实施与离线验收报告

日期：2026-12-26 · 目标原版：`G:\game\Guns of Succubus 2`（Unity 2019.4.3f1 · Windows x86 · Mono）

---

## 一、原版只读完整性核验（R01）

所有构建与重打包操作均在独立副本中完成，优化前后原版核心文件摘要严格一致：

| 原版文件 | 字节数 | 核验 SHA-256 | 状态 |
|---|---:|---|---|
| `Guns_of_Succubus2_Data/data.unity3d` | 903,597,898 | `5359CB4FC7098F395849A33EE7205769C4CDC693B809597AA197E4CD5C1E10C7` | PASS（未修改） |
| `Guns_of_Succubus2_Data/Managed/Assembly-CSharp.dll` | 681,984 | `F69B97F99FDD27C01D9422D7476C0DC9A7D9DE26F93DA1467D1ABB456EF025EF` | PASS（未修改） |

---

## 二、分阶段构建产物与插件编译结果

- **托管补丁插件**：`builds/GOS2Improve.dll`（由 `src/GOS2Improve/*.cs` 编译，目标 x86，零警告）
  - SHA-256：`C0EED7FCC8DE37D6CF4432B55655D4A68CEF6E8149DB6D7CF11BF62A0648AD45`
- **分阶段可运行副本**（均内置 `GOS2_IsolatedSave` 存档隔离、`build_manifest.json` 摘要清单与独立开关配置）：
  1. `baseline/`：原版逻辑 + 存档隔离 + 缓冲遥测（基线采集版）
  2. `builds/01-story/`：启用 Stage 1 P0 剧情边界、空行与回调修复
  3. `builds/02-cache/`：叠加 Stage 2 P1 场景 Sprite 缓存、2 组对白预读与零 GC 打字机
  4. `builds/03-assets/`：叠加 Stage 3 P1 无损去重 `data.unity3d`（`SHA256=6680c780ef1b6559cd042bd7ad47a99f5c884de728a81be6921c5a2d330fe884`）
  5. `builds/04-logic/`：叠加 Stage 4 高频逻辑 IL 转译优化（Player / Collision / Cursor / Boss011）

---

## 三、离线验证实测数据

### 1. S06 全量剧情脚本离线校验（`bench/s06_validation_report.json`）

- 真实剧情脚本遍历：**94 / 94**
- 未处理异常 / 越界：**0**
- 重复转场：**0**
- 剩余未解决告警：**0**
- 命中并自动修复的真实脚本缺陷（5 处）：
  1. `scenario/01_intro/006_06` 第 203 行：`Right2:Delete` → `Vector:Right2`
  2. `scenario/01_intro/009_02` 第 323 行：`OffMesageBacks` → `OffMesageBack`
  3. `scenario/01_intro/003_02_banish` 第 17 行：`@Vector:Left1\u3000` → `Left1`
  4. `scenario/01_intro/003_01` 第 56 行：`@Vector:Delete ` → `Delete`
  5. `scenario/01_intro/004_01` 第 39 行：`@Vector:Delete ` → `Delete`
- 合成边界用例（7/7 通过，0 异常）：空文件、纯空行、CRLF 换行、无末尾换行 EOF、缺参数指令、未知事件回调、缺失贴图路径。

### 2. Stage 3 (P1) 无损纹理去重与 A01 回读验证（`bench/stage3_assets_report.json`）

| 指标 | 原版 | 优化后 (`03-assets`) | 变化 |
|---|---:|---:|---:|
| `sharedassets19.assets` 跨文件外部引用 / 其他 `.resS` 使用者 | — | 0 / 0 | 确认安全内部去重 |
| 全属性匹配去重纹理对象数 / 重写内部 PPtr 数 | 0 | 688 / 688 | 100% 命中文件内重复上限 |
| `sharedassets19.assets.resS` 纹理流字节 | 412,881,928 B (393.75 MiB) | 350,770,128 B (334.52 MiB) | **-59.234 MiB (-15.04%)** |
| `data.unity3d` 压缩包总字节 | 903,597,898 B (861.74 MiB) | 899,956,527 B (858.26 MiB) | **-3.473 MiB** |
| `38_Sleepy_B_L` 唯一纹理 ID 数（总引用 116 帧） | 116 | 58 | 帧哈希 100% 一致 |
| `38_Sleepy_B_R` 唯一纹理 ID 数（总引用 116 帧） | 116 | 58 | 帧哈希 100% 一致 |
| 21 个场景列表 & `Epiroge` 动画事件回读校验 | 基线 | 完全一致 | **A01 PASS** |

### 3. Stage 3 (P2) `Grenadia_Stand_` 局部差分试点与 A02 校验（`bench/stage3_delta_pilot_report.json`）

| 指标 | 实测值 | 验收标准（`plan/验收用例.md`） | 结果 |
|---|---:|---|---|
| 试点样本数与尺寸 | 20 张 · 785×1024 RGBA32 | `Grenadia_Stand_` 20 张 | 匹配 |
| 选定固定底图 | `grenadia_stand_0001` | 固定底图，支持随机访问 | 匹配 |
| 原始未压缩 RGBA32 合计 | 61.328 MiB | — | — |
| 差分原始载荷 + 图块索引合计 | 31.048 MiB | 下降 ≥ 40% | **-49.37% PASS** |
| 原始单图 LZ4 合计 | 15.618 MiB | — | — |
| `.gdelta` 归档总大小（含头、索引、LZ4 图块） | 8.088 MiB | 下降 ≥ 40% | **-48.21% PASS** |
| 正序/倒序/随机 60 次完整重建逐像素校验 | 60/60 一致（0 像素偏差） | 逐像素无损（含透明通道） | **A02 PASS** |
| Python/NumPy CPU 整帧拼图耗时（P50 / P95） | 12.99 ms / 37.37 ms | 避免每帧 CPU 拼整图上传 | 建议运行时采用缓存单次解码或 GPU 叠加 |

- **`image/09_boss` 专项审计**：共 102 张 1570×2048 RGBA32，原始合计 **1,251.09 MiB**（LZ4 压缩 **191.06 MiB**）。建议缩略列表场景使用 512px 高度缩略图（单张约 1.0 MiB，内存降约 92%），放大浏览保留原图。

---

## 四、实机回放验收指引

本轮已完成全部离线构建、静态校验与回读核验；实机帧率与交互回放（`S01~S05`、`P01~P02`、`G01~G02`）可直接按以下顺序在隔离副本中运行并自动写入 `bench/bench_records.csv`：

1. 启动 `baseline\Guns_of_Succubus2.exe`，按 `plan/验收用例.md` 跑通基线（存档自动隔离在 `baseline\GOS2_IsolatedSave`）。
2. 依次运行 `builds\01-story` → `builds\02-cache` → `builds\03-assets` → `builds\04-logic` 的可执行文件，退场后自动采集 P50/P95/P99、长帧计数、加载与 Sprite 创建次数、缓存命中、GC 与内存数据。
3. 最终复验时在 `com.gos2improve.plugin.cfg` 中将 `EnableTelemetry = false` 以完成未插桩对比。
