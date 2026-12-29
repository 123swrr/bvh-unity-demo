# bvh-unity-demo

基于 **Unity 6（URP 17.3）** 的实时 3D 球体物理演出与多后端性能对比沙盒，通过 **C# P/Invoke** 集成自研 C++17 物理内核（[bvh-broadphase](https://github.com/123swrr/bvh-broadphase)），与 Unity 自带 **PhysX** 在同一场景下进行实测对比。

## 主要功能

- **2D → 3D 分幕演出**：
  - 第一幕：正视 2D 矩形框，静止球被飞入球斜撞，支持短暂慢动作拆解
  - 第二幕：矩形框沿 Z 轴平滑展开为 3D 玻璃箱，摄像机由正视平滑切换至 3D 透视
  - 第三幕：持续按设定速率生成球体至 `刚体数量上限`（默认 `2500`，支持手动输入）
- **6 后端实时无缝切换**：
  - `Unity PhysX`（默认使用 `Physics.Simulate(dt)` 手动步进并隔离回调开销）
  - 自研 C++17 引擎（纯 DLL 驱动，移除 Unity `Collider` 与 `Rigidbody`）：`BruteForce` / `PointerBVH` / `FlatMedian` / `FlatSAH` / `FlatBinnedSAH`
  - 自研后端间切换零重建，右上角实时展示 `宽相 / 窄相 / 求解` 分阶段毫秒耗时
- **双界面设计**：
  - **主仿真界面**：满屏沉浸视图 + 右上角迷你工具条（暂停 / 重播 / 设置 / 性能曲线）与可折叠中文设置抽屉（`刚体数量上限`、`生成速率`、`恢复系数`、`重力模拟`、`求解器迭代次数`、`可视化选项`）
  - **性能曲线界面**：按每 `50` 个刚体分桶取平均值，同图叠加展示 6 条后端的 **`单步物理耗时 (ms)`** 曲线（含 `16.67 ms` 参考虚线），支持一键导出 CSV

## N = 550 → 5,000 实测对比

> 测试条件：单次求解迭代、零摩擦、关闭 `OnCollisionEnter` 回调、开启重力、全动态球体。原始数据见 [BenchmarkResults/physics_benchmark_20261229_122508.csv](BenchmarkResults/physics_benchmark_20261229_122508.csv)。

![Real-Time 3D Sphere Physics Benchmark](docs/unity_physics_n5000.png)

| `N` | Unity PhysX | BruteForce | FlatSAH *(33-scan)* | FlatBinnedSAH | PointerBVH | FlatMedian |
|---:|---:|---:|---:|---:|---:|---:|
| `1000` | `3.64 ms` | `1.42 ms` | `2.15 ms` | `0.68 ms` | `0.77 ms` | **`0.58 ms`** |
| `2500` | `9.94 ms` | `9.53 ms` | `6.65 ms` | `2.38 ms` | `2.62 ms` | **`2.26 ms`** |
| `3500` | `15.98 ms` | `17.93 ms` | `9.93 ms` | `3.83 ms` | `3.87 ms` | **`3.45 ms`** |
| **`5000`** | **`24.86 ms`** | **`38.46 ms`** | **`14.41 ms`** | **`5.80 ms`** | **`5.54 ms`** | **`5.38 ms`** |

- `BruteForce` 在 `N = 2750` 反超 `Unity PhysX`，并于 `N = 3350` 突破 `16.67 ms`；`Unity PhysX` 于 `N = 3650` 突破；自研 4 种 BVH 后端在 `N = 5000` 下全部保持在 `6 ms` 以内。
- *说明：对比中移除了 `Unity PhysX` 侧的 `OnCollisionEnter` 回调税（`N=1000~1500` 耗时下降 13%~17%）；PhysX 仍包含通用刚体引擎架构开销，自研 DLL 为轻量化纯平移球体管线。*

## 运行环境与目录

- Unity 版本：**`6000.3.30f1`**（URP `17.3.0`，New Input System `1.20.1`，IMGUI `1.0.0`）
- 平台：Windows x86_64

```text
bvh-unity-demo/
├── Assets/
│   ├── Plugins/x86_64/bvh_broadphase.dll   # 静态链接自研 C++17 物理内核
│   ├── Scenes/SampleScene.unity
│   └── Scripts/
│       ├── BvhNative.cs                    # C ABI v2 P/Invoke 绑定
│       ├── SphereDemoConfig.cs             # 确定性初始参数与配置
│       ├── BenchmarkGraphView.cs           # 实时性能曲线面板与 CSV 导出
│       └── UnityPhysxSphereDemo.cs         # 主仿真控制与双界面 UI
├── BenchmarkResults/                       # 导出的性能曲线 CSV
└── docs/unity_physics_n5000.png
```

打开工程后加载 `Assets/Scenes/SampleScene.unity` 并点击 **Play** 即可运行。如需重新编译原生插件，请在 [bvh-broadphase](https://github.com/123swrr/bvh-broadphase) 仓库中构建并覆盖 `Assets/Plugins/x86_64/bvh_broadphase.dll`。
