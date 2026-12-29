

这个是梦魔之枪1链接：https://pan.baidu.com/s/1JlYXt4Q-yImcqFCqvxTKsg 提取码：n4cm     

这个是梦魔之枪2(已打优化补丁)链接：https://pan.baidu.com/s/1KRvNqEyzJyXZGEwLgpbnLQ?pwd=jmsa 提取码: jmsa 

梦魔之音 SOS https://pan.baidu.com/s/1NfdHebgLo78raS8cFF0dxw?pwd=2kv2 提取码: 2kv2

【[PC|ACT|汉化] 天娜觉醒（附下载链接）-哔哩哔哩】 https://b23.tv/YE9C3am

圣诞魅魔
百度: https://pan.baidu.com/s/1BiTBaUBlcvXmuAb7yI_Sfg?pwd=8fg4
 夸克：https://pan.quark.cn/s/3afb650b326d?pwd=aDY5
解压密码：梅酱

# 《Guns of Succubus 2》原版为什么卡？优化补丁改了什么？

**GOS2-improve v1.3.0** · Windows 版 · Steam / 中文汉化版  
[**下载最新补丁**](https://github.com/GESK360/GOS2-improve/releases/latest) · [安装与还原说明](#安装与还原)

**按下跳过，画面黑了好几秒。看对白时，角色一换表情，画面又顿一下。** 玩家感觉都是“卡”，背后的原因却不一样。前一种主要看切换场景时游戏要准备多少东西，后一种要看游戏在显示每一句话、每一张图时重复做了多少工作。

## 为什么跳过剧情还要等？

跳过对白，只是告诉游戏“这段不用演了”。下一场战斗要用的画面和声音，游戏照样得准备。

原版有个很费时间的习惯。进入场景时，它会把要用的许多声音文件提前完整展开，放进电脑内存。哪怕一首几分钟的音乐才要播放第一秒，游戏也可能已经忙着准备最后一秒。碰上好几段长音乐一起处理，就容易在黑屏时等很久。

补丁把声音按长短分开处理。71 段长音频可以边读边播，56 段中等长度的音频先压缩着放在内存里，播放时再展开。开枪、命中这类很短的声音仍提前准备，让玩家按下按键时能及时听到反馈。

还有一部分等待来自画面本身慢慢变黑、再慢慢亮起来。补丁让这种黑白转场以原来的 **2.8 倍速度**播放，并缩短配套的等待时间。子弹飞行、敌人出场和战斗背景仍按原来的节奏播放。

## 为什么只是换个表情，画面也会顿？

比如第四关有一段对话，剧本里要换图 **155 次**，其实只用到了 **26 张不同的图**。角色刚刚笑过，过几句又笑一次，原版就可能重新找图，再做一遍把它放上屏幕的准备工作。

补丁会把最近用过的图留在手边。玩家读当前这句话时，游戏就开始准备后面两组对白可能用到的图。用过的图能直接再用，放不下时先清理暂时用不到的图。这样就能把一部分工作挪到玩家读字的时间里。

动画也有类似的浪费。比如一个打瞌睡的小图标，动画里有 116 个画面位置，实际只有 58 张不同的图。就像翻页动画里有两页画得一模一样，完全可以把同一张画展示两次。补丁让这类动画共用相同的图片，调整了 **688 处重复图片的使用方式**，保留原来的顺序和停留时间。

另有一项试验针对“只动嘴角，整张人物图却要存一遍”的情况。项目拿 20 张立绘试过只保存一张底图和变化的部分，压缩后少占约 48% 的空间。**这只是一组立绘的试验结果，安装补丁不会让整个游戏缩小一半。**

## 为什么有时对白不往下走，或者按键没反应？

- **剧情读到空行或最后一行。** 原版有时会去读一行根本不存在的字，或者在已经开始切场后又收到一次切场指令。补丁让游戏先检查还有没有下一行，同一次转场只执行一次，并修正了 5 处具体的剧情指令问题。项目对 94 份剧情文件做了自动检查。
- **文字一个字一个字出现。** 原版每显示一个字都要单独安排一次等待。补丁改成看经过了多少时间，算出现在应该显示到第几个字，减少反复准备和清理的工作。
- **菜单和战斗反复做相同的检查。** 比如某个按钮已经显示了，下一瞬间又让它“显示一次”。补丁会记住常用对象的位置，状态没变时就跳过多余操作，也简化了判断玩家碰到什么东西的过程。
- **Shift 爆发被吞。** 原版有时先扣次数，随后才发现角色正在闪避或暂时不能行动，结果技能没放出来。补丁先检查能否释放，并把稍早按下的按键记住 0.15 秒，减少白扣次数的情况。

补丁还增加了橙色受击框。战斗中按 **F8**，就能看到主角身上哪一块被子弹碰到才算受伤。无敌时框会变淡，也能在游戏设置里关闭。

## 能少等多久？

下面是项目在同一台电脑上记录的加载时间。表里比较的是已经做过部分优化的 v1.1 和进一步调整声音、图片与转场的 v1.2。v1.3 延续了这些优化。

| 玩家做的事 | 较早的补丁 | 后续补丁 | 少等约 |
|---|---:|---:|---:|
| 跳过开场，进入第一段对话 | 3.58 秒 | 0.40 秒 | 3.18 秒 |
| 第四关剧情结束，进入战斗 | 6.23 秒 | 0.32 秒 | 5.91 秒 |
| 第四关打完，进入选择画面 | 7.60 秒 | 1.15 秒 | 6.45 秒 |

**玩家最容易感受到的是切场少等几秒。** 项目提到的“快 19.6 倍”只对应表中第四关进入战斗的那次加载。它不能用来推算战斗画面会流畅多少，也不能把全部提速归功于某一项改动。不同电脑上的等待时间会有差异。

想核对数字，可以查看[项目测试报告](https://github.com/GESK360/GOS2-improve/blob/main/docs/optimization_report.md)、[声音与图片处理记录](https://github.com/GESK360/GOS2-improve/blob/main/bench/stage3_assets_report.json)和[安装补丁实际修改的内容](https://github.com/GESK360/GOS2-improve/blob/main/tools/build_patcher_payload.py)。

---

## 安装与还原

前往 [**Releases 页面**](https://github.com/GESK360/GOS2-improve/releases/latest) 下载单文件安装器 **`GOS2_Improve_Patcher.exe`**（仅约 3 MiB，零依赖）：

1. 双击运行 `GOS2_Improve_Patcher.exe`，自动识别 Steam 游戏目录（也可点击「浏览...」手动选择含 `Guns_of_Succubus2.exe` 的文件夹）。
2. 按需勾选优化项（默认已全部启用，且**默认不隔离存档**，完整兼容 Steam 正式存档与云同步）。
3. 点击 **「一键安装 / 更新补丁」**（约 3 秒完成），直接从 Steam 启动游戏即可。
4. 如需恢复原版，点击 **「一键还原 / 卸载补丁」** 可在约 3 秒内逐字节无损还原 `data.unity3d` 并清理插件，存档完全保留。

> 本仓库仅包含优化插件源代码、一键安装器源码、离线构建/校验/重打包工具链、静态审计脚本与优化分析文档，**不包含任何原版游戏二进制或美术/音频资源**。

---

<details>
<summary>展开查看技术细节与测试数据（v1.3.0）</summary>

## 核心优化内容与实测数据（v1.3.0）

| 阶段 / 模块 | 优化内容 | 实测效果 / 校验结果 |
|---|---|---|
| **Stage 1 (P0)** · `StoryBoundaryModule` | 统一修复 `OP_LoadText` / `Intro_LoadText` / `Event_LoadText` 的空行 `Substring(0,1)`、EOF 越界、重复切场与 5 处脚本缺陷（含 `006_06:203`、`009_02:323` 与 3 处 `@Vector` 尾部空白） | **94/94 真实脚本 + 7/7 合成用例离线校验 0 错误（S06）** |
| **Stage 2 (P1)** · `StoryCacheModule` + `TypewriterModule` | 按场景 LRU 纹理/Sprite 缓存（64 MiB 软上限、屏上钉选、等待期提前预读 2 组对白）；零 GC 累计时间打字机 | 消除换图重复 `Sprite.Create` 与每字 `WaitForSeconds` 分配 |
| **Stage 2b** · `SceneLoadOptModule` + `TransitionSpeedModule` | 切场加载期间提权至 `ThreadPriority.High` + `priority=100`；纯黑/白屏过场遮罩与配对 `Invoke` 延时 **2.8× 同步加速**（严格排除选关漩涡、商店霓虹、战斗背景 `BackGroundAnim`、Boss 出场与子弹速度） | 彻底告别拖沓的黑屏渐入渐出，场景与战斗动画 100% 保持原速 |
| **Stage 3 (P1)** · 音频流式化 + 纹理去重 | 全游戏 9 个资产包 127 首长/中音频改为 `Streaming` / `CompressedInMemory`（保留 112 首 <4s 战斗短音效 `DecompressOnLoad` 零延迟）+ `sharedassets19.assets` **688 份重复纹理去重** | 消除 **1,476.36 MiB（1.44 GiB）** 切场 Vorbis→PCM 硬解码：`002_Stage004` 加载 **6,233 ms → 318 ms（19.6×）**，`003_Op→003_Intro` **3,583 ms → 402 ms（8.9×）**，峰值私有内存 **1,880 MiB → 517 MiB（省 1.36 GiB）**；21 场景与 A01 校验 100% PASS |
| **Stage 3 (P2)** · `tools/delta_pilot.py` | `Grenadia_Stand_` 20 张立绘固定底图 + 32×32 图块无损差分试点 | 原始 RGBA 降 **49.37%**、LZ4 降 **48.21%**，60/60 次重建逐像素零误差（A02） |
| **Stage 4** · `LogicOptModule` | Harmony Transpiler 优化 `PlayerController.Update`（缓存 `Transform.Find` + 守卫 59 处 `SetActive`）、`PlayerCollisionController.OnTriggerStay2D`（66 处 `get_tag==` → 零分配 `CompareTag`）、`CursorController.Update` 与 `Boss011Controller.Update` | 零逻辑/随机数顺序偏移，显著降低战斗与菜单热路径开销 |
| **Stage 4b (QoL)** · `HitboxDisplayModule` + `ShiftBurstFixModule` | **战斗主角橙色实际受击判定框**（1:1 映射 `PlayerCollision` 碰撞器，无敌帧自动变淡，内置游戏 `OPTION` 界面开关 + `F8` 快捷键）；**修复 `Shift` 爆发**（改为按下即触发 + 150ms 输入缓冲 + 先校验后扣次数 + 零白扣补执行兜底 + 1.35s 防软锁看门狗） | 彻底解决 `Shift` 爆发没反应与扣次数无效果问题 |

</details>

---

<details>
<summary>从源码构建（开发者）</summary>

### 环境要求

- Windows（内置 `.NET Framework v4.0.30319\csc.exe`，无需额外安装 .NET SDK）
- Python 3.12（`UnityPy==1.25.4`、`dnfile==0.18.0`、`dncil==1.0.2`、`lz4==4.4.5`、`numpy==2.3.5`）
- [BepInEx 5.x win_x86](https://github.com/BepInEx/BepInEx/releases) 解压至 `deps/bepinex/`

### 构建与验证命令

```powershell
# 1. 编译优化插件 GOS2Improve.dll (v1.3.0)
powershell -ExecutionPolicy Bypass -File .\tools\build_plugin.ps1

# 2. 生成极速原地块级 UnityFS 补丁数据 (unityfs_patch.bin, 仅 41/41113 块)
python .\tools\build_patcher_payload.py

# 3. 打包单文件独立一键安装器 release\GOS2_Improve_Patcher.exe
powershell -ExecutionPolicy Bypass -File .\tools\build_patcher_exe.ps1

# 4. 离线全量脚本校验 (S06) & 原版只读完整性核验 (R01)
python .\tools\validate_scripts.py
powershell -ExecutionPolicy Bypass -File .\tools\verify_all.ps1
```

</details>

---

## 文档索引

- [游戏优化计划](plan/游戏优化计划.md) · [静态检查依据](plan/检查依据.md) · [验收用例](plan/验收用例.md)
- [技术架构与实现说明](docs/architecture.md)
- [优化实施与实测验收报告](docs/optimization_report.md)
