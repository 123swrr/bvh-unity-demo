using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEngine;

namespace BvhDemo
{
    public struct BenchmarkSample
    {
        public int BodyCount;
        public double AvgStepMs;
        public int SampleSteps;
    }

    public sealed class BenchmarkSeries
    {
        public string Name;
        public Color Color;
        public readonly List<BenchmarkSample> Samples = new List<BenchmarkSample>(64);
    }

    /// <summary>
    /// 独立的性能采样器与「性能曲线」UI 面板：
    /// - 支持 Unity PhysX 与 5 种自研 C++ 碰撞后端在同一张曲线图上叠加对比
    /// - 仅绘制纯净的「单步物理耗时 (ms)」折线图（按每 50 个刚体分桶并取平均值）
    /// </summary>
    public sealed class BenchmarkGraphView
    {
        public const int BucketStep = 50;

        private readonly Dictionary<string, BenchmarkSeries> _seriesMap = new Dictionary<string, BenchmarkSeries>();
        private readonly List<string> _backendNames = new List<string>();
        private string _activeBackend = "Unity PhysX";

        private int _currentBucket = -1;
        private double _accumStepMs;
        private int _accumStepCount;
        private float _bucketElapsed;
        private bool _currentBucketLocked;

        private Texture2D _whiteTex;
        private GUIStyle _titleStyle;
        private GUIStyle _subLabelStyle;
        private GUIStyle _smallRightStyle;
        private GUIStyle _smallCenterStyle;

        public string ActiveBackend => _activeBackend;
        public string LastExportMessage { get; private set; } = string.Empty;

        public BenchmarkGraphView()
        {
            RegisterBackend("Unity PhysX",   new Color(0.24f, 0.78f, 1.00f));
            RegisterBackend("BruteForce",    new Color(1.00f, 0.36f, 0.32f));
            RegisterBackend("PointerBVH",    new Color(1.00f, 0.68f, 0.22f));
            RegisterBackend("FlatMedian",    new Color(0.72f, 0.48f, 1.00f));
            RegisterBackend("FlatSAH",       new Color(1.00f, 0.44f, 0.72f));
            RegisterBackend("FlatBinnedSAH", new Color(0.24f, 0.88f, 0.50f));
        }

        public void RegisterBackend(string name, Color color)
        {
            if (_seriesMap.ContainsKey(name)) return;
            _seriesMap[name] = new BenchmarkSeries { Name = name, Color = color };
            _backendNames.Add(name);
        }

        public void SelectBackend(string name)
        {
            if (!_seriesMap.ContainsKey(name) || _activeBackend == name) return;
            FlushCurrentBucket();
            _activeBackend = name;
            ResetAccumulator();
        }

        public void ClearActiveSeries()
        {
            if (_seriesMap.TryGetValue(_activeBackend, out BenchmarkSeries s))
            {
                s.Samples.Clear();
            }
            ResetAccumulator();
            LastExportMessage = string.Empty;
        }

        public void ClearAllSeries()
        {
            foreach (var kv in _seriesMap)
            {
                kv.Value.Samples.Clear();
            }
            ResetAccumulator();
            LastExportMessage = string.Empty;
        }

        public void ResetAccumulator()
        {
            _currentBucket = -1;
            _accumStepMs = 0.0;
            _accumStepCount = 0;
            _bucketElapsed = 0f;
            _currentBucketLocked = false;
        }

        public void RecordFrame(int bodyCount, double stepMs, bool hasStep, float realDt, bool allowBucketFlush)
        {
            if (bodyCount < 10) return;
            int bucket = Mathf.Max(BucketStep, Mathf.RoundToInt(bodyCount / (float)BucketStep) * BucketStep);

            if (_currentBucket != bucket)
            {
                if (allowBucketFlush) FlushCurrentBucket();
                _currentBucket = bucket;
                _accumStepMs = 0.0;
                _accumStepCount = 0;
                _bucketElapsed = 0f;
                _currentBucketLocked = false;
            }

            if (_currentBucketLocked) return;

            _bucketElapsed += realDt;
            if (_bucketElapsed < 0.12f) return;

            if (hasStep)
            {
                _accumStepMs += stepMs;
                _accumStepCount++;
            }

            if (_accumStepCount >= 4)
            {
                UpsertSample(_activeBackend, _currentBucket, _accumStepMs / _accumStepCount, _accumStepCount);
            }

            if (allowBucketFlush && _bucketElapsed >= 1.8f && _accumStepCount >= 4)
            {
                _currentBucketLocked = true;
            }
        }

        public void FlushCurrentBucket()
        {
            if (_currentBucket > 0 && _accumStepCount > 0)
            {
                UpsertSample(_activeBackend, _currentBucket, _accumStepMs / _accumStepCount, _accumStepCount);
            }
        }

        private void UpsertSample(string backend, int bucket, double avgMs, int steps)
        {
            if (!_seriesMap.TryGetValue(backend, out BenchmarkSeries series)) return;

            for (int i = 0; i < series.Samples.Count; i++)
            {
                if (series.Samples[i].BodyCount == bucket)
                {
                    series.Samples[i] = new BenchmarkSample
                    {
                        BodyCount = bucket,
                        AvgStepMs = avgMs,
                        SampleSteps = steps
                    };
                    return;
                }
            }

            series.Samples.Add(new BenchmarkSample
            {
                BodyCount = bucket,
                AvgStepMs = avgMs,
                SampleSteps = steps
            });
            series.Samples.Sort((a, b) => a.BodyCount.CompareTo(b.BodyCount));
        }

        public string ExportCsv()
        {
            FlushCurrentBucket();
            string dir = Path.Combine(Directory.GetCurrentDirectory(), "BenchmarkResults");
            Directory.CreateDirectory(dir);
            string path = Path.Combine(dir, $"physics_benchmark_{DateTime.Now:yyyyMMdd_HHmmss}.csv");

            var sb = new StringBuilder();
            sb.AppendLine("backend,body_count,avg_step_ms,sample_steps");
            foreach (string name in _backendNames)
            {
                BenchmarkSeries s = _seriesMap[name];
                foreach (BenchmarkSample pt in s.Samples)
                {
                    sb.AppendLine($"{s.Name},{pt.BodyCount},{pt.AvgStepMs:F4},{pt.SampleSteps}");
                }
            }

            File.WriteAllText(path, sb.ToString(), Encoding.UTF8);
            LastExportMessage = "已导出";
            return path;
        }

        public bool DrawPanel(
            int maxBodies,
            bool nativeReady,
            Action<string> onBackendChanged,
            Action onClose)
        {
            EnsureStyles();

            DrawSolidRect(new Rect(0f, 0f, Screen.width, Screen.height), new Color(0.03f, 0.05f, 0.09f, 0.88f));

            float panelW = Mathf.Min(980f, Screen.width - 40f);
            float panelH = Mathf.Min(520f, Screen.height - 40f);
            Rect panelRect = new Rect((Screen.width - panelW) * 0.5f, (Screen.height - panelH) * 0.5f, panelW, panelH);

            DrawSolidRect(panelRect, new Color(0.08f, 0.11f, 0.17f, 0.98f));
            DrawSolidRect(new Rect(panelRect.x, panelRect.y, panelRect.width, 3f), new Color(0.24f, 0.72f, 1.0f, 0.9f));
            DrawRectOutline(panelRect, new Color(0.28f, 0.42f, 0.62f, 0.75f), 1.2f);

            bool shouldClose = false;
            GUILayout.BeginArea(new Rect(panelRect.x + 22f, panelRect.y + 16f, panelRect.width - 44f, panelRect.height - 32f));

            // 顶部标题栏：性能曲线
            GUILayout.BeginHorizontal();
            GUILayout.Label("性能曲线", _titleStyle);
            GUILayout.FlexibleSpace();
            if (GUILayout.Button("清空当前", GUILayout.Width(78f), GUILayout.Height(28f))) ClearActiveSeries();
            if (GUILayout.Button("清空全部", GUILayout.Width(78f), GUILayout.Height(28f))) ClearAllSeries();
            if (GUILayout.Button(string.IsNullOrEmpty(LastExportMessage) ? "导出 CSV" : LastExportMessage, GUILayout.Width(78f), GUILayout.Height(28f))) ExportCsv();
            if (GUILayout.Button("返回场景", GUILayout.Width(86f), GUILayout.Height(28f)))
            {
                shouldClose = true;
                onClose?.Invoke();
            }
            GUILayout.EndHorizontal();

            GUILayout.Space(8f);

            // 碰撞后端选择栏（点击即切换仿真后端并记录对应曲线）
            GUILayout.BeginHorizontal();
            GUILayout.Label("碰撞后端：", _subLabelStyle, GUILayout.Width(72f));
            for (int i = 0; i < _backendNames.Count; i++)
            {
                string bName = _backendNames[i];
                bool isUnity = (bName == "Unity PhysX");
                bool enabled = isUnity || nativeReady;
                bool isSel = (bName == _activeBackend);

                GUI.enabled = enabled;
                GUI.color = isSel ? _seriesMap[bName].Color : (enabled ? new Color(0.88f, 0.91f, 0.96f) : new Color(0.55f, 0.58f, 0.65f));
                string label = isSel ? $"● {bName}" : bName;
                if (GUILayout.Button(label, GUILayout.MinWidth(104f), GUILayout.Height(26f)))
                {
                    if (bName != _activeBackend)
                    {
                        SelectBackend(bName);
                        onBackendChanged?.Invoke(bName);
                    }
                }
            }
            GUI.enabled = true;
            GUI.color = Color.white;
            GUILayout.FlexibleSpace();
            GUILayout.EndHorizontal();

            GUILayout.Space(12f);

            // 单张宽阔清晰的「单步物理耗时 (ms)」对比图
            float chartH = Mathf.Max(230f, panelRect.height - 134f);
            float chartW = panelRect.width - 44f;
            Rect msRect = GUILayoutUtility.GetRect(chartW, chartH);
            DrawMsChart(msRect, maxBodies);

            GUILayout.EndArea();
            return shouldClose;
        }

        private void DrawMsChart(Rect rect, int maxBodies)
        {
            DrawSolidRect(rect, new Color(0.05f, 0.07f, 0.12f, 0.96f));
            DrawRectOutline(rect, new Color(0.22f, 0.31f, 0.44f, 0.9f), 1f);

            const float padL = 56f;
            const float padR = 26f;
            const float padT = 34f;
            const float padB = 42f;
            const float refMs = 16.67f;

            Rect plot = new Rect(rect.x + padL, rect.y + padT, rect.width - padL - padR, rect.height - padT - padB);

            float maxX = Mathf.Max(BucketStep * 2, maxBodies);
            float maxY = 20f;
            foreach (var kv in _seriesMap)
            {
                foreach (var pt in kv.Value.Samples)
                {
                    if (pt.BodyCount > maxX) maxX = Mathf.Ceil(pt.BodyCount / 100f) * 100f;
                    if (pt.AvgStepMs > maxY * 0.90) maxY = (float)(pt.AvgStepMs * 1.18);
                }
            }
            maxY = Mathf.Max(maxY, refMs * 1.15f);

            // 左上标题 + 右上图例/最新读数
            GUI.Label(new Rect(rect.x + padL, rect.y + 8f, 200f, 20f), "单步物理耗时 (ms)", _subLabelStyle);
            if (_seriesMap.TryGetValue(_activeBackend, out BenchmarkSeries activeSeries) && activeSeries.Samples.Count > 0)
            {
                BenchmarkSample latest = activeSeries.Samples[activeSeries.Samples.Count - 1];
                GUI.color = activeSeries.Color;
                GUI.Label(new Rect(plot.xMax - 240f, rect.y + 8f, 240f, 20f),
                    $"{activeSeries.Name}  N={latest.BodyCount} : {latest.AvgStepMs:F2} ms", _smallRightStyle);
                GUI.color = Color.white;
            }

            // 水平网格线 + Y 轴刻度
            Color gridCol = new Color(0.22f, 0.30f, 0.42f, 0.45f);
            for (int i = 0; i <= 4; i++)
            {
                float t = i / 4f;
                float val = Mathf.Lerp(0f, maxY, t);
                float py = Mathf.Lerp(plot.yMax, plot.yMin, t);
                DrawLine(new Vector2(plot.xMin, py), new Vector2(plot.xMax, py), gridCol, 1f);
                GUI.Label(new Rect(rect.x + 2f, py - 9f, padL - 8f, 18f), $"{val:F0}", _smallRightStyle);
            }

            // 垂直网格线 + X 轴刻度
            const int xTicks = 5;
            for (int i = 0; i <= xTicks; i++)
            {
                float t = i / (float)xTicks;
                int nVal = Mathf.RoundToInt(Mathf.Lerp(0f, maxX, t));
                float px = Mathf.Lerp(plot.xMin, plot.xMax, t);
                DrawLine(new Vector2(px, plot.yMin), new Vector2(px, plot.yMax), gridCol, 1f);
                GUI.Label(new Rect(px - 26f, plot.yMax + 4f, 52f, 16f), nVal.ToString(), _smallCenterStyle);
            }
            GUI.Label(new Rect(plot.xMin, plot.yMax + 21f, plot.width, 16f), "刚体数量", _smallCenterStyle);

            // 16.67 ms 参考虚线
            if (refMs <= maxY)
            {
                float refT = refMs / maxY;
                float refY = Mathf.Lerp(plot.yMax, plot.yMin, refT);
                Color refColor = new Color(1.0f, 0.36f, 0.28f, 0.85f);
                DrawDashedLine(new Vector2(plot.xMin, refY), new Vector2(plot.xMax, refY), refColor, 1.5f, 8f, 6f);
                GUI.color = refColor;
                GUI.Label(new Rect(plot.xMax - 140f, refY - 19f, 136f, 18f), "16.67 ms (60 FPS)", _smallRightStyle);
                GUI.color = Color.white;
            }

            // 绘制所有后端曲线
            bool anySample = false;
            foreach (string name in _backendNames)
            {
                BenchmarkSeries s = _seriesMap[name];
                if (s.Samples.Count == 0) continue;
                anySample = true;

                bool isActive = (name == _activeBackend);
                float lineWidth = isActive ? 2.8f : 1.9f;
                Color c = isActive ? s.Color : new Color(s.Color.r, s.Color.g, s.Color.b, 0.72f);

                Vector2 prev = Vector2.zero;
                for (int i = 0; i < s.Samples.Count; i++)
                {
                    BenchmarkSample pt = s.Samples[i];
                    float tx = Mathf.Clamp01(pt.BodyCount / maxX);
                    float ty = Mathf.Clamp01((float)(pt.AvgStepMs / maxY));
                    Vector2 cur = new Vector2(Mathf.Lerp(plot.xMin, plot.xMax, tx), Mathf.Lerp(plot.yMax, plot.yMin, ty));

                    if (i > 0) DrawLine(prev, cur, c, lineWidth);
                    float dot = isActive ? 7f : 5f;
                    DrawSolidRect(new Rect(cur.x - dot * 0.5f, cur.y - dot * 0.5f, dot, dot), c);
                    prev = cur;
                }
            }

            if (!anySample)
            {
                GUI.Label(plot, "暂无采样数据 — 返回场景运行后自动采集", _smallCenterStyle);
            }
        }

        private void DrawSolidRect(Rect rect, Color color)
        {
            GUI.color = color;
            GUI.DrawTexture(rect, _whiteTex);
            GUI.color = Color.white;
        }

        private void DrawRectOutline(Rect rect, Color color, float thickness)
        {
            DrawSolidRect(new Rect(rect.xMin, rect.yMin, rect.width, thickness), color);
            DrawSolidRect(new Rect(rect.xMin, rect.yMax - thickness, rect.width, thickness), color);
            DrawSolidRect(new Rect(rect.xMin, rect.yMin, thickness, rect.height), color);
            DrawSolidRect(new Rect(rect.xMax - thickness, rect.yMin, thickness, rect.height), color);
        }

        private void DrawDashedLine(Vector2 a, Vector2 b, Color color, float width, float dashLen, float gapLen)
        {
            float dist = Vector2.Distance(a, b);
            if (dist < 0.01f) return;
            Vector2 dir = (b - a) / dist;
            float cursor = 0f;
            while (cursor < dist)
            {
                float end = Mathf.Min(cursor + dashLen, dist);
                DrawLine(a + dir * cursor, a + dir * end, color, width);
                cursor += dashLen + gapLen;
            }
        }

        private void DrawLine(Vector2 a, Vector2 b, Color color, float width)
        {
            Vector2 d = b - a;
            float len = d.magnitude;
            if (len < 0.5f) return;

            float angle = Mathf.Atan2(d.y, d.x) * Mathf.Rad2Deg;
            Matrix4x4 saved = GUI.matrix;
            Color savedCol = GUI.color;

            GUI.color = color;
            GUIUtility.RotateAroundPivot(angle, a);
            GUI.DrawTexture(new Rect(a.x, a.y - width * 0.5f, len, width), _whiteTex);

            GUI.matrix = saved;
            GUI.color = savedCol;
        }

        private void EnsureStyles()
        {
            if (_whiteTex == null) _whiteTex = Texture2D.whiteTexture;
            if (_titleStyle == null)
            {
                _titleStyle = new GUIStyle(GUI.skin.label)
                {
                    fontSize = 18,
                    fontStyle = FontStyle.Bold,
                    normal = { textColor = new Color(0.94f, 0.97f, 1.0f) }
                };
            }
            if (_subLabelStyle == null)
            {
                _subLabelStyle = new GUIStyle(GUI.skin.label)
                {
                    fontSize = 12,
                    normal = { textColor = new Color(0.82f, 0.89f, 0.98f) }
                };
            }
            if (_smallRightStyle == null)
            {
                _smallRightStyle = new GUIStyle(GUI.skin.label)
                {
                    fontSize = 11,
                    alignment = TextAnchor.MiddleRight,
                    normal = { textColor = new Color(0.72f, 0.80f, 0.92f) }
                };
            }
            if (_smallCenterStyle == null)
            {
                _smallCenterStyle = new GUIStyle(GUI.skin.label)
                {
                    fontSize = 11,
                    alignment = TextAnchor.MiddleCenter,
                    normal = { textColor = new Color(0.72f, 0.80f, 0.92f) }
                };
            }
        }
    }
}
