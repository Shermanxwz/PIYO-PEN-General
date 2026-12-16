**简体中文** | [English](README.en.md)

# PIYO-PEN-General · 小猴点读笔资源转换

将兼容的 `.bnl` 点读资源转换成小猴点读笔可用的 `.bxl` 文件。已有的 `.bxl` 通过校验后直接复制。**电脑可以自动转换，写入点读笔需要你手动确认。**

| 你想做什么 | 从这里开始 |
| --- | --- |
| 在 Windows 批量转换并导入点读笔 | [下载源码 ZIP](https://github.com/Shermanxwz/PIYO-PEN-General/archive/refs/heads/main.zip)，完整解压后双击 `Install.cmd`。托盘程序使用系统的 .NET Framework 在本机编译，无需安装 Python。 |
| 只转换一本书或比对参考文件 | 用 [Python 3 转换器](tools/convert_one.py) 处理单个文件。可选 `--reference` 比对已知结果，`--report` 输出 JSON 报告。 |

**当前源码版本 1.0.0** 支持 Ver03、Ver04 和 Ver09 三种文件头。转换时只改写偏移 184 至 187 的四个字节，保留原件，并回读输出文件校验 SHA-256。可查阅 [Windows 验收记录](docs/acceptance-1.0.0.md)。

---

## 核心功能与架构

| 模块 | 实现方式与说明 |
| --- | --- |
| **Windows 桌面托盘程序** | C#（`src/PiyoConverter.cs`），系统 .NET Framework + WinForms，支持静默开机自启、托盘驻留、窗口拖拽/按钮添加资源 |
| **自动安装与本地编译** | `Install.cmd` + `Install.ps1`，本地编译 `PiyoConverter.exe`、自动执行 16 项内置自检并创建桌面与开机启动快捷方式 |
| **无损流式转换引擎** | 按文件头自动识别版本标记与参数，仅修改 BNL 第 `184–187` 字节模式字段，流式读写不占高内存，写后回读校验 SHA-256 |
| **安全 USB 导入器** | 自动识别含「点读课本」目录的 `PIYO PEN` 可移动盘（不绑定固定盘符），多支同时连接时拒绝写入，强制预留 ≥ 64 MiB 空间 |
| **内置自检与独立复核工具** | `src/SelfTests.cs`（16 项内置自检）+ `vectors.json`（768 组编码向量）+ `tools/convert_one.py`（独立 Python 3 单文件转换器） |

---

## 安装与使用

1. 下载此仓库的 ZIP 并解压到本机目录。
2. 在日常使用的 Windows 账号下双击 **`Install.cmd`**。安装程序会自动编译工具、运行 16 项自检，并创建桌面快捷方式与登录自启项。
3. 打开桌面的 **「点读资源-待转换」**，放入 `.bnl` 或 `.bxl` 文件（压缩包需先解压）。
4. 文件写入稳定后（通常约 10～20 秒），工具自动生成结果到 **「已转换」**；已有 `.bxl` 会校验后直接复制，不重复转换。
5. 连接小猴点读笔，打开 **「小猴点读转换」**，点击 **「导入点读笔」**。完成后从 Windows 安全弹出设备。

> 也可以在工具窗口点击「添加资源」或直接拖入文件。关闭窗口后程序会继续在系统托盘静默运行（右键托盘图标可退出）；升级前请先退出正在运行的实例。

---

## 安全处理规则

- **精确字节级修改**：根据文件头识别版本与参数，仅修改 BNL 第 `184–187` 字节模式字段，始终保留原文件。
- **完整性与冲突保护**：流式读写并在生成后重新读回验证 SHA-256；同名且内容一致自动跳过，同名不同内容明确报错绝不静默覆盖。
- **受控目录扫描**：自动扫描仅限「待转换」及其一级子文件夹（上限 3,000 个文件），不跟随网络盘、目录联接（Junction）和云端占位文件；占用中文件自动延后重试。
- **防误写硬件保护**：转换后需手动点击按钮导入，插上点读笔**不会**自动写入；仅向 `PIYO PEN` 可移动盘的「点读课本」目录新增 BXL，预留至少 64 MiB 剩余空间，绝不修改固件、录音或已有资源。
- **持久化状态与日志上限**：处理状态持久化，重启不重复转换未变动文件；运行日志有大小上限。

---

## 支持版本与验收验证

识别的文件头版本标记：

| 版本标记 | 处理方式 |
| --- | --- |
| `20210926Ver03` | 识别参数后转换或校验 BXL |
| `20220913Ver04` | 识别参数后转换或校验 BXL |
| `20251224Ver09` | 识别参数后转换或校验 BXL |

> BNL 参数 `81` 明确排除；未知版本不猜测转换，不提供反向 BXL→BNL 或固件修改。

已完成 **18 项 Windows 验收检查**（含 768 组独立 Python 编码向量）：
- **A381**：生成结果与官方 BXL 逐字节完全一致。
- **S100《动物大发现》**：生成结果与实机可用转换包 SHA-256 完全一致。
- 覆盖重复文件、同名冲突、源文件占用、未知版本、状态恢复与缺失输出恢复等边界场景。详见 [验收记录](docs/acceptance-1.0.0.md)。

---

## 文件位置

| 内容 | 默认路径 |
| --- | --- |
| 程序目录 | `%LOCALAPPDATA%\PiyoConverter` |
| 待转换、已转换与记录 | `%USERPROFILE%\小猴点读转换` |
| 开机自启 | 当前用户 Windows 启动文件夹中的快捷方式 |

---

## 开发、自检与命令行工具

Windows 安装时会自动执行不依赖真实图书文件的 **16 项自检**，也可在 PowerShell 手动运行：

```powershell
$app = Join-Path $env:LOCALAPPDATA 'PiyoConverter'
$report = Join-Path $env:TEMP 'piyo-self-test.json'
$p = Start-Process (Join-Path $app 'PiyoConverter.exe') `
  -ArgumentList ('--self-test --report "' + $report + '"') -Wait -PassThru
Get-Content -LiteralPath $report -Encoding UTF8
if ($p.ExitCode -ne 0) { throw '自检失败' }
```

独立 Python 单文件转换器（不覆盖已有输出文件）：

```bash
python3 tools/convert_one.py input.bnl output.bxl --report result.json
```

---

## 停用与卸载

- **停用自启**：右键托盘图标退出，删除启动文件夹中的「小猴点读转换」快捷方式。
- **完全卸载**：删除 `%LOCALAPPDATA%\PiyoConverter` 与两个桌面快捷方式；`%USERPROFILE%\小猴点读转换` 中的原件与已转换资源默认保留，由用户自行决定是否清理。

## 规则来源与声明

转换规则参考公开提供的 [小点读转换器](https://xiaodiandu.com/)，本仓库为独立实现；官方 BNL/BXL 对照文件仅用于本地验收，不随代码分发。本工具非点读笔厂商官方软件。
