# 猫咪格斗卡牌 · Unity ML-Agents BC

一个可运行、可复现的 Unity 6 单场卡牌战斗课程项目。项目使用固定 12 张牌的“猫咪格斗”规则，由确定性教师策略录制演示，再以 **PPO + Behavioral Cloning** 训练自动出牌智能体。BC 直接配置在 PPO YAML 的 `behavioral_cloning` 段中，不使用 `offline_bc` 独立训练器。

![战斗界面](report_assets/gameplay.png)

## 已实现内容

- 固定牌组、固定单场战斗：玩家 HP 50、法力 3，敌方 HP 60，敌方意图按 `8 / 8 / 16` 循环。
- 每回合抽 5 张、手牌上限 10、回合末弃全部手牌，抽牌堆不足时洗回弃牌堆；当前使用确定性抽牌顺序。
- 57 维归一化观察：10 个手牌槽位 × 5 维 + 7 维全局状态；空槽使用 `(-1, 0, 0, 0, 0)`。
- 离散动作 `[2, 10]`：Branch 0 选择“打牌 / 结束回合”，Branch 1 选择手牌槽位；`CollectDiscreteActionMasks` 屏蔽空槽和费用不足的牌。
- 不挂 `DecisionRequester`，仅在玩家决策点手动调用 `RequestDecision()`；`OnEpisodeBegin` 与回合切换职责分离。
- 稀疏终局奖励（胜 `+1`、败 `-1`），可选的每回合净伤害 `× 0.01` 奖励默认关闭。
- 图片化 uGUI：卡牌原图不叠文字、双背景 0.5 秒交替、敌方意图置于敌人上方、格挡白字位于血条前，并带出牌拖拽/飞出动画。

![训练曲线](report_assets/training_curve.png)

## 本机验证结果

以下数据来自当前仓库对应的一次真实运行，原始摘要见 [`report_assets/training_metrics.json`](report_assets/training_metrics.json)，训练状态见 [`results/card_bc_v1/run_logs/training_status.json`](results/card_bc_v1/run_logs/training_status.json)。

| 项目 | 实际结果 |
| --- | ---: |
| 教师演示 | 55 局 / 660 决策步 |
| 训练步数 | 200,000 |
| BC 损失（5k → 40k） | 1.21009 → 0.07063 |
| 最终训练平均奖励 | 1.000 |
| ONNX 推理评测 | 100 / 100 胜 |
| 评测平均回合数 | 4.0 |

> 当前环境和抽牌顺序均是固定的，因此 100 / 100 只能说明该确定性场景下策略稳定，不能外推为随机牌序或新卡组上的泛化能力。

最终模型：

- [`Assets/Models/CardBattle.onnx`](Assets/Models/CardBattle.onnx)：用于编辑器内设为 `Inference Only`。
- [`Assets/Resources/CardBattle.onnx`](Assets/Resources/CardBattle.onnx)：用于独立播放器命令行推理评测。
- [`results/card_bc_v1/CardBattle.onnx`](results/card_bc_v1/CardBattle.onnx)：训练输出原件。三份文件内容一致。

## 已验证环境

| 组件 | 版本 |
| --- | --- |
| Unity Editor | 6000.0.30f1（Unity 6 LTS；要求 6000.0+） |
| `com.unity.ml-agents` | 4.0.0 |
| `com.unity.ai.inference` | 2.2.1（随 ML-Agents 锁定解析） |
| Python | 3.10.12 |
| PyTorch | 2.5.1+cu124（满足 2.1.1～2.8.0） |
| `mlagents` / `mlagents-envs` | 1.1.0 |

本机为 Windows + NVIDIA GPU 环境，训练同时支持 CPU 回退。依赖声明位于 [`Packages/manifest.json`](Packages/manifest.json) 与 [`Packages/packages-lock.json`](Packages/packages-lock.json)。

## 目录结构

```text
.
├─ Assets/
│  ├─ Scripts/
│  │  ├─ Card.cs                 # 卡牌数据模型与固定牌组
│  │  ├─ CardGameManager.cs      # 牌堆、手牌、费用、HP、意图、破绽、格挡、胜负
│  │  ├─ CardGameAgent.cs        # Agent 五方法与教师策略
│  │  └─ CardGameUI.cs           # 图片 UI、槽位刷新与出牌动画
│  ├─ Editor/EnvironmentVerifier.cs
│  ├─ Scenes/CardBattle.unity
│  ├─ Demonstrations/CardBattle.demo
│  ├─ Models/CardBattle.onnx
│  ├─ Resources/CardBattle.onnx
│  └─ UI/Sprites/                # 可直接替换的图片素材
├─ config/card_bc_trainer.yaml   # PPO + Behavioral Cloning
├─ Packages/                     # Unity 包清单
├─ ProjectSettings/              # Unity 项目设置
├─ results/card_bc_v1/           # 训练结果、checkpoint、事件日志与最终 ONNX
├─ report_assets/                # 实际游戏截图、训练曲线与指标摘要
└─ README.md
```

`Library/`、`Build/`、`Logs/`、`UserSettings/`、IDE 工程文件、Python 缓存、ML-Agents 自动生成的 `Timers` 以及仅保存在本地的课程报告和带本机路径的日志，均已在 [`.gitignore`](.gitignore) 中排除，不会随仓库上传。

## 在 Unity 中运行

1. 用 Unity Hub 打开仓库根目录，推荐 Unity `6000.0.30f1` 或任意更新的 Unity 6000.0 LTS。
2. 打开场景 `Assets/Scenes/CardBattle.unity`，确认运行目标为 Game 视图并点击 **Play**。
3. 场景中的 `CardBattleRoot` 已挂载 `CardGameManager`、`CardGameAgent`、`CardGameUI`、`BehaviorParameters` 与 `DemonstrationRecorder`。
4. 默认 `Behavior Type = Heuristic Only`，会按教师策略自动完整打完一局。可在 Inspector 中调整 `decisionIntervalSeconds` 与 `resultDisplaySeconds` 放慢演示。

### 切换到训练好的 ONNX

1. 停止 Play，选中场景中的 `CardBattleRoot`。
2. 在 `Behavior Parameters` 中将 **Model** 设为 `Assets/Models/CardBattle.onnx`。
3. 将 **Behavior Type** 设为 `Inference Only`，按需勾选 `Deterministic Inference`。
4. 在 `Demonstration Recorder` 中取消勾选 **Record**。
5. 点击 **Play**。加载 `Assets/Resources/CardBattle.onnx` 的独立播放器命令行模式见下文推理评测。

## UI 占位图替换

`CardGameUI.cs` 中已经暴露 `backgroundSpriteA`、`backgroundSpriteB`、`enemySprite`、`playerSprite`、`enemyIntentSprite`、`enemyDefendIntentSprite`、`blockIconSprite`、`vulnerableIconSprite`、`hpBarBackgroundSprite`、`hpBarFillSprite`、`victorySprite`、`defeatSprite` 与 `cardSprites[7]`。在 `CardBattleRoot` 的 Inspector 中替换即可；引用缺失时会自动回退为纯色/文字占位。

| 用途 | 当前文件 | 现有尺寸 | 建议比例 |
| --- | --- | ---: | --- |
| 交替背景 A/B | `UI/Sprites/bg_1.jpg`、`bg_2.jpg` | 1787×1079 | 16:10 或 16:9 |
| 7 张卡面 | `UI/Sprites/card_0_strike.jpg` … `card_6_ironwave.jpg` | 1079×1440 | 3:4 竖图 |
| 敌人 / 主角 | `enemy.png`、`player.png` | 831×797、885×737 | 约 1:1，透明 PNG |
| 血条底 / 填充 | `hp_bar_empty.png`、`hp_bar_full.png` | 991×166 | 约 6:1 |
| 攻击 / 防御意图 | `intent_attack.png`、`intent_defend.png` | 126×278、160×202 | 约 1:2 |
| 格挡 / 破绽图标 | `block_shield.png`、`vulnerable.png` | 160×202、160×197 | 约 4:5，透明 PNG |
| 胜利 / 失败 | `victory.png`、`defeat.png` | 944×561、944×558 | 约 16:9，透明 PNG |

卡牌直接显示整张图片，不再叠加名称、费用或数值文字；格挡数字以白色覆盖在血条前，敌方意图图标与数值放在敌人上方。

## 规则与建模摘要

| ID | 牌名 | 类型 | 费用 | 效果 | 数量 |
| ---: | --- | --- | ---: | --- | ---: |
| 0 | 猫抓 | 攻 | 1 | 6 伤害 | 3 |
| 1 | 炸毛护身 | 技 | 1 | 5 格挡 | 3 |
| 2 | 哈气破绽 | 攻 | 2 | 8 伤害 + 2 层破绽 | 1 |
| 3 | 蓄力猛抓 | 攻 | 2 | 14 伤害 | 2 |
| 4 | 连环猫抓 | 攻 | 1 | 5 伤害 × 2 | 1 |
| 5 | 舔毛淡定 | 技 | 1 | 8 格挡 + 抽 1 | 1 |
| 6 | 连挠带挡 | 攻 | 1 | 5 伤害 + 5 格挡 | 1 |

- 破绽使每段攻击伤害变为 `FloorToInt(基础伤害 × 1.5)`，敌方回合结束时层数减 1；连环猫抓逐段计算，连挠带挡的伤害受破绽影响而格挡不受。
- 玩家下回合开始时清空格挡；玩家 HP ≤ 0 或敌方 HP ≤ 0 时立即结束战斗。
- Agent 观察为 57 维归一化向量，动作空间为 `Discrete [2, 10]`，终局奖励为胜 `+1`、败 `-1`。
- 教师策略优先级、动作掩码和回合流转详见 [`CardGameAgent.cs`](Assets/Scripts/CardGameAgent.cs) 与 [`CardGameManager.cs`](Assets/Scripts/CardGameManager.cs)。

## 录制、训练与复现

以下命令均在仓库根目录的 PowerShell 中执行。先准备已安装 `mlagents==1.1.0`、Python 3.10.12 与兼容 PyTorch 的环境。

### 1. 规则校验并构建 Windows 播放器

将 `$unity` 改为本机 Unity 6 的 `Unity.exe` 路径：

```powershell
$unity = 'D:\SOFTWARE\Unity\Editors\6000.0.30f1\Editor\Unity.exe'

& $unity -batchmode -nographics -quit `
  -projectPath (Get-Location).Path `
  -executeMethod EnvironmentVerifier.VerifyCardBattleHeuristic `
  -logFile "$env:TEMP\card-battle-verify.log"

& $unity -batchmode -nographics -quit `
  -projectPath (Get-Location).Path `
  -executeMethod EnvironmentVerifier.BuildCardBattlePlayer `
  -logFile "$env:TEMP\card-battle-build.log"
```

构建产物位于 `Build/CardBattle/CardBattle.exe`，该目录被 Git 忽略。

### 2. 重新录制教师演示（可选）

仓库已包含 55 局 / 660 步的 `Assets/Demonstrations/CardBattle.demo`。如需重新录制：

```powershell
.\Build\CardBattle\CardBattle.exe --record-demo --demo-steps=660 `
  --demo-dir="$PWD\Assets\Demonstrations" -batchmode -nographics
```

### 3. BC + PPO 训练与恢复

核心配置位于 [`config/card_bc_trainer.yaml`](config/card_bc_trainer.yaml)：`strength=1.0`、BC `steps=40000`、`samples_per_update=0`、`hidden_units=128`、`num_layers=2`、`batch_size=64`、`buffer_size=2048`、`max_steps=200000`、`summary_freq=5000`。

仓库结果对应原始 run id `card_bc_v1`。重新训练时使用新的 run id，避免覆盖已提交结果：

```powershell
mlagents-learn config/card_bc_trainer.yaml --run-id=card_bc_repro `
  --env=Build/CardBattle/CardBattle.exe --num-envs=4 --no-graphics
```

中断后续训：

```powershell
mlagents-learn config/card_bc_trainer.yaml --run-id=card_bc_repro --resume `
  --env=Build/CardBattle/CardBattle.exe --num-envs=4 --no-graphics
```

查看 TensorBoard：

```powershell
tensorboard --logdir results/card_bc_repro
```

`mlagents-learn` 会在训练结束时自动导出 ONNX。将最终模型放入 Unity 资源目录：

```powershell
Copy-Item results\card_bc_repro\CardBattle.onnx Assets\Models\CardBattle.onnx -Force
Copy-Item results\card_bc_repro\CardBattle.onnx Assets\Resources\CardBattle.onnx -Force
```

### 4. ONNX 自动评测

独立播放器会从 `Assets/Resources/CardBattle.onnx` 加载模型，并以确定性推理完成指定局数：

```powershell
.\Build\CardBattle\CardBattle.exe --inference-eval --eval-episodes=100 `
  -batchmode -nographics
```

日志末尾应出现 `CARD_BATTLE_EVAL_SUMMARY episodes=100 wins=100 winRate=1.0000 avgTurns=4.000`（固定场景下）。

## 仓库说明

- 已保留最终 ONNX、教师演示、TensorBoard 事件、训练状态和少量 checkpoint，便于直接复现与检查。
- `results/` 中的模型与事件文件由 ML-Agents 生成，不要手工编辑二进制文件。
- 本仓库仅包含工程源码、运行素材、训练结果与复现说明，不包含课程报告或个人身份信息。
- 本仓库尚未指定开源许可证；如需公开复用，请先补充合适的 `LICENSE`。
