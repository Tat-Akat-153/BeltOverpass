# Belt Overpass / 传送带立交

**Dyson Sphere Program · BepInEx 5 · 作者 Tat-Akat-153 · v1.5.0**

[English](#english) · [简体中文](#简体中文)

---

## 简体中文

### 这是什么

当你拖拽传送带、路径穿过机器并出现“与其他物体碰撞”时，按 **一次 LeftAlt + C** 即可。本次拖拽会持续自动搜索：先尝试向上越过障碍，上升无解时自动尝试向下；越过机器并拖出足够引道后自动降回原高度。继续延长路径或遇到更多障碍时**不需要再按第二次**。确认建造、按恢复键或关闭建造工具后，本次自动会话结束。

默认先用**全局球面 A*** 从起点到终点搜索最短可行路线：以起点到终点的大圆为轴建立球面坐标，取消走廊宽度和长度限制（横向与纵向均可达上百米），综合平地、左右偏移、斜坡和垂直上下（需科技）搜索最短路径，并把生成的节点序列交给原版完整校验。A* 无解或被原版拒绝时，自动回退到逐段避障：对每段障碍分别计算「垂直上下」（大方块削成楼梯）和「左右偏移」，取更短者并合并；仍不行再回退斜坡。障碍拖到光标末端、尚未连接时保持抬高；起点或转弯离障碍太近时会继续向前找位置。**0.35 秒内连按两次** `LeftAlt + C` 强制使用斜坡。

它**不是强制建造/关闭碰撞**。每个候选高度都会交给游戏原生 `BuildTool_Path.CheckBuildConditions()` 重新检查；碰撞、坡度、弯道、端口、物品、建造范围和科技高度限制仍由原版裁决。找不到合法路径时，保留原来的红色碰撞提示，不会生成穿墙带。

### 操作

| 操作 | 默认快捷键 |
|---|---|
| 为当前被阻挡的传送带寻找立交（默认垂直上下） | **LeftAlt + C**（按一次） |
| 本次拖拽强制使用斜坡 | **LeftAlt + C**（0.35 秒内连按两次） |
| 恢复当前路径的原始高度 | **LeftAlt + LeftShift + R** |

- 快捷键可在 `BepInEx/config/TatAkat153.BeltOverpass.cfg` 中修改，也可使用 BepInEx 配置管理器。
- 默认只在按键后尝试。将 `Auto try on collision` 改为 `true` 后，同一条新路径检测到建筑碰撞时会自动尝试一次；失败后不会在同一位置反复扫描。
- 移动鼠标改变水平路线、切换传送带物品或改变端点后，旧方案自动失效，不会套用到新路径。
- 成功后直接点击左键建造即可；也可以继续移动鼠标调整或延长路径，本 Mod 会在本次按键会话内自动重算。
- 如果机器尚未完全越过、后方还没有下降引道，自由光标末端可能暂时保持抬高；继续向后拖过机器后会自动下降。

### 特性

- **一次按键、全程自动**：一次触发后跟随当前拖拽持续工作，直到确认建造、手动恢复或关闭工具。
- **全局 A* 最短路径**：从起点到终点在球面网格上综合平地、左右、斜坡与垂直上下搜索最短可行路线（无走廊宽度/长度限制），再由原版校验。
- **逐段避障兜底**：A* 不可用时按每段障碍分别比较垂直上下（大方块削成楼梯）与左右偏移，取更短者并合并；连按两次强制斜坡。
- **末端保持抬高**：障碍拖到光标末端、尚未连接时不再要求下降引道。
- **多障碍阶梯贴合**：不同碰撞点分别学习所需净空；高障碍高、低障碍低，障碍间在坡度允许时下降，不把整条路径抬成同一高度。
- **向上与向下双向搜索**：默认先向上，上升受头顶空间或高度/坡度限制时自动尝试向下，而不是一律抬高或要求再次按键。
- **半格高度**：最小高度步长为原版 `4/3` 高度格的一半，即 `2/3` 米；是否能使用仍由原版坡度/连接规则决定。
- **障碍后回落**：优先只修改碰撞区及其引道，通过后回到该路径原来的高度剖面。
- **多障碍**：同一条拖拽路径上的多个碰撞点由同一个高度剖面处理。
- **保留原有坡度**：高度偏移相对于每个原生节点的原始半径计算，不会把已有上坡/下坡整体拉平。
- **接口保护**：路径首尾及已有连接保持原高度；弯道和接口附近会按原版规则限制升降。
- **失败安全**：候选失败不会确认建造，不扣除物品，不写入工厂；异常时恢复原版预览与提示。
- **单 DLL**：路径规划代码已合并进 `BeltOverpass.dll`，不需要额外的 Core DLL。
- **LDBTool 可选**：不依赖 LDBTool，也不修改任何物品/科技原型；已安装 LDBTool 时可正常共存。

### 安装

1. 安装适用于当前游戏版本的 **BepInEx 5**（Thunderstore 依赖：`xiaoye97-BepInEx-5.4.17`）。
2. 将 `BeltOverpass.dll` 放到：

   ```text
   Dyson Sphere Program/
   └─ BepInEx/
      └─ plugins/
         └─ BeltOverpass/
            └─ BeltOverpass.dll
   ```

3. 启动游戏。首次加载后会生成配置文件。
4. 不需要安装 LDBTool。

也可以使用 r2modman / Gale / Thunderstore Mod Manager 从本 Release 的压缩包进行本地安装（若管理器支持本地 zip）。

### 配置

配置文件：`BepInEx/config/TatAkat153.BeltOverpass.cfg`

| 配置项 | 默认值 | 说明 |
|---|---:|---|
| `Search hotkey` | `LeftAlt+C` | 搜索立交路径 |
| `Restore original height hotkey` | `LeftAlt+LeftShift+R` | 恢复原高度 |
| `Auto try on collision` | `false` | 碰撞时自动尝试一次 |
| `Prefer lower on equal cost` | `false` | 默认先向上、必要时向下；开启后同代价优先下降 |
| `Try sideways avoidance` | `true` | 垂直验证后继续比较左右偏移，只有更短时才采用 |
| `Maximum raise (height levels)` | `12` | 相对原路径的上升上限（整格；支持半格搜索） |
| `Maximum lower (height levels)` | `6` | 相对原路径的下降上限（整格） |
| `Maximum slope` | `0.78` | 保守坡度；解锁垂直建造后可由原版接受更陡方案 |
| `Maximum sideways offset (cells)` | `6` | 左右避障最多偏移多少格 |
| `Maximum column shift (nodes)` | `4` | 升降位置被挡时，竖柱最多往外挪几格 |
| `Maximum candidates per path` | `72` | 每条路径最多验证的候选数，每帧最多应用并检查一个 |
| `Show compact status` | `true` | 显示搜索/成功/失败状态 |
| `Verbose logging` | `false` | 在 `BepInEx/LogOutput.log` 记录候选失败细节 |

> 实际可建高度还受游戏内“垂直建造”等科技、星球地表、地基和建筑端口限制。提高配置上限不等于绕过这些限制。

### 兼容性

- 开发引用：Dyson Sphere Program `0.10.35.29659` 游戏程序集、BepInEx `5.4.21`、.NET Framework 4.7.2。
- 未使用 IL 改写，也未替换碰撞方法；仅对 `DeterminePreviews`、`UpdateCollidersForCursor`、`CheckBuildConditions` 和工具关闭添加 Harmony 后置补丁。
- 与修改传送带路径/预览的 Mod 通常可共存；若其他 Mod 在本 Mod 之后再次覆盖节点高度，以其执行顺序和原生检查结果为准。
- 本 Mod 不发送自定义多人网络包。多人游戏中仍由主机执行原有建造与校验；不要把“预览通过”理解为绕过主机反作弊或物品校验。
- 不新增物品、不修改存档结构、不需要新档，可随时移除。移除后不会破坏已建好的传送带。

### 已知边界

- 机器与端口之间的空间不足以布置坡道时，原版规则会拒绝该路线；此时需要后退一两格再开始拖拽、换一个接入面、增加直线引道，或改用分流/环绕。
- 极低净空、机器紧贴接口、连续急弯或头顶同时有障碍时，可能没有合法的上升/下降空间。这是预期行为，Mod 会保留原版提示。
- 下降不能穿过地表、地基或下方建筑；上升不能穿过头顶建筑或超过游戏高度上限。
- 本版本针对普通传送带拖拽路径（`BuildTool_Path`），不处理分拣器、蓝图粘贴、批量蓝图升级或建筑复制。

### 从源码构建

需要 .NET SDK 8（或能构建 `net472` 的 SDK）。首次还原需要访问 BepInEx NuGet 源。

```bash
dotnet restore src/BeltOverpass.Plugin/BeltOverpass.Plugin.csproj
dotnet build src/BeltOverpass.Plugin/BeltOverpass.Plugin.csproj -c Release
dotnet run --project tests/BeltOverpass.Tests/BeltOverpass.Tests.csproj -c Release
```

输出：`src/BeltOverpass.Plugin/bin/Release/net472/BeltOverpass.dll`

发布包结构与校验值可通过 GitHub Actions 工作流或本地 `scripts/package.sh` 生成。

### 验证说明

- 已通过当前游戏引用程序集编译，0 警告 / 0 错误。
- 路径规划核心包含 217 项无 Unity 依赖的回归测试，覆盖半格、多障碍阶梯、一次按键会话、自由末端与回落、接口固定、弯道水平、地面/高度上限、定向净空学习、坡道不足、原有坡道保留、垂直台阶对齐、楼梯削切、末端抬高、混合避障、相邻范围冲突、起点/转弯紧邻障碍、A* 最短路径/绕行/翻越/斜坡不转弯/超长路径与宽绕行。
- **尚未进行实机建造验收**。首次在新游戏版本使用时，建议先在测试存档确认：跨机器直行、连续多台机器、下降、转弯后升降、已有传送带接口及点击建造，并分别确认垂直上下与连按两次的斜坡模式。若原版更新改变内部 API，请查看 Release 的兼容版本说明。

### 许可证

MIT。详见 [LICENSE](LICENSE)。

---

## English

### Overview

When a belt path collides with a building, press **LeftAlt+C**. Belt Overpass searches for a local vertical profile that clears the obstacle and returns to the original height afterwards. With the vertical construction tech unlocked the belt steps straight up and down by default; a double press within 0.35 s forces ramps, and without that tech only ramps are possible.

This does **not** disable collisions or force placement. Every candidate is checked by the game's native `BuildTool_Path.CheckBuildConditions()`, including slope, bend, port, item, reach and height-limit rules. If no valid profile exists, the vanilla collision error remains.

### Controls

| Action | Default |
|---|---|
| Find a bypass for the current blocked belt (vertical by default) | **LeftAlt+C** (single press) |
| Force ramps for the current drag | **LeftAlt+C** (double press within 0.35 s) |
| Restore the original profile | **LeftAlt+LeftShift+R** |

The hotkeys and behavior are configurable in `BepInEx/config/TatAkat153.BeltOverpass.cfg`. LDBTool is optional and is **not** required.

### Installation

Install BepInEx 5 for Dyson Sphere Program, then place `BeltOverpass.dll` in:

```text
Dyson Sphere Program/BepInEx/plugins/BeltOverpass/BeltOverpass.dll
```

The plugin is a single DLL and does not add items or change save data. It can be removed at any time without removing existing belts.

### Compatibility and validation

Built against game assemblies `0.10.35.29659`, BepInEx `5.4.21`, and .NET Framework 4.7.2. The implementation uses Harmony postfixes only; it does not rewrite native collision code or send custom multiplayer packets.

Compilation and 217 geometry/interaction regression tests pass. In-game construction validation is still required. If a route has insufficient straight approach space, blocked headroom, occupied ports or invalid bends, the original collision/error prompt is intentionally preserved.

### License

MIT — see [LICENSE](LICENSE).
