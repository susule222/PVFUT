# PVFUT

关于 `pvfUtility`（2027 适配版）源码参考与相关补丁工具集合。

## 目录结构

```text
.
├── pvfUtility-master/          # pvfUtility 主工程源码（不含 lib/ 第三方 DLL）
└── patches/
    ├── desc_fix/               # Lv115 装备觉醒精简 & 全量物品描述缺陷修复补丁
    │   ├── compat_src/         # PvfUtility.Equipment115.Compat 源码（含 STC/TST 剥离、新职业/武器/部位/交易/消耗品映射与属性格式化）
    │   ├── patcher/            # dnlib 补丁工具（扩展 EquipmentType 枚举 + 替换内嵌资源与方法转发）
    │   ├── verify/             # 115CN / 115US 校验与回归测试工具
    │   └── bundle.py           # .NET v6 单文件包解包 / 替换成员脚本
    ├── SpeedOpt2027/           # 2027 版加载与索引性能优化补丁
    │   ├── PvfUtility.SpeedOpt/
    │   ├── SpeedOptTool/
    │   └── SpeedOptBench/
    ├── notify_patch/           # 通知系统补丁与打包脚本
    │   ├── helper/
    │   ├── patcher/
    │   └── bundle_tool.py
    ├── splash_patch/           # 动态启动画面补丁
    │   ├── helper/
    │   └── patcher/
    └── no_addskill_patch/      # 宠物预览隐藏附加技能文本补丁
        └── patcher/
```

## 主要补丁说明

- **`patches/desc_fix/`**：
  - 精简 Lv115 `【装备觉醒】` 属性显示（单行展示 `0阶：技攻 X% / 增益 Y`，隐藏空觉醒块、来源路径与内部 `[grade]`）。
  - 扩展 `EquipmentType` 枚举（`27..39`：`武器装扮`、`护石`、`耳环`、`融合石`、`誓约`、`星蕴石`、`勋章`、`护符`、`名称装饰卡`、`辅助武器`、`奇异装备`、`技能武器`、`技能上衣`）。
  - 修复 `MP最大值` 缺右括号 `)`、负数双符号 `+-`、`.00` 冗余小数、零值属性、`[rigidity]` 误标 `硬直`、`[item aura]` `0px`、`[skill levelup]` 新职业报错中断、套装 `[skill data up]` 循环步进 bug、附魔卡片 `未识别` 部位及 `ItemName` 富文本标签残留。
  - 补齐 `弓箭手`、`帝国骑士`、23 种装备/武器子类型（含 `枪锚`、`妖影弓` 等）、交易属性与 50 种现代 `.stk` 分类。
  - 修复无效 `-1/0` 的 `[set item master]` / `[part set index]` 导致右侧显示“套装主代码文件不存在 / 找不到套装主文件”面板的问题。
- **`patches/SpeedOpt2027/`**：`PvfGroup`、`NewNkpiArchive`、`Cn100` 及哈希/加解密路径性能优化与基准测试，新增 `CompactPoolState` 与 `DiskBackedArchive` 内存/磁盘优化。
- **`patches/notify_patch/` & `patches/splash_patch/`**：通知与动态启动画面补丁器源码及 `helper/` 运行时辅助源码（`splash_patch` 保留原 600×400 前景排版，仅将静态加载背景替换为 60 FPS 动态 3D 粒子波浪极光背景）。
- **`patches/no_addskill_patch/`**：隐藏宠物预览 `PvfCode.PetPreviewInfo.GetAdditionalSkillText` 附加技能文本。

## 说明

- 为保持仓库精简，已通过 `.gitignore` 排除体积较大的第三方程序集（`pvfUtility-master/lib/`）、编译输出（`bin/`、`obj/`）、运行包与备份文件（`*.exe`、`*.bak*`、`*.pvf`）。
- 本地构建时，可使用 `patches/desc_fix/bundle.py` 从你的运行版 `.exe` 解出依赖 DLL，放置到对应引用目录后执行 `dotnet build -c Release`。
- `patches/desc_fix`（引用路径已统一为 `..\extracted\` 与 `..\out\PvfCode.Models.dll`）与 `patches/SpeedOpt2027` 补丁位置正交；若 `SpeedOptTool` 基于未包含 `desc_fix` 的旧基线重新打包，请在打包后重新在 `PvfCode.Models.dll` / `PvfCode.Services.dll` 上叠加 `patches/desc_fix`（以免 `EquBlueAttributes` 回退导致“无法识别的职业类型 请联系作者”）。
