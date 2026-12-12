namespace WinMon.Contracts.Hardware;

public sealed class FanCurvePoint
{
    public float TempC { get; set; }
    public float Percent { get; set; }

    public FanCurvePoint() { }

    public FanCurvePoint(float tempC, float percent)
    {
        TempC = tempC;
        Percent = percent;
    }
}

public sealed class FanCurveRule
{
    public string ControlId { get; set; } = "*";
    public string TempSource { get; set; } = "Max(CPU,GPU)";
    public bool Enabled { get; set; } = true;
    public float HysteresisC { get; set; } = 3f;
    public float MaxStepPerSec { get; set; } = 15f;
    public List<FanCurvePoint> Points { get; set; } = [];
}

public sealed class FanControlConfig
{
    public bool Enabled { get; set; } = false;
    public string ActiveProfile { get; set; } = "均衡";
    private float _overheatOverrideC = 95f;
    public float OverheatOverrideC
    {
        get => _overheatOverrideC;
        set => _overheatOverrideC = Math.Clamp(value, 85f, 105f);
    }
    public float OverheatReleaseC { get; set; } = 82f;
    public Dictionary<string, List<FanCurveRule>> Profiles { get; set; } = CreateDefaultProfiles();

    public static Dictionary<string, List<FanCurveRule>> CreateDefaultProfiles() => new()
    {
        ["静音"] =
        [
            new FanCurveRule
            {
                ControlId = "*",
                TempSource = "Max(CPU,GPU)",
                HysteresisC = 4f,
                MaxStepPerSec = 10f,
                Points =
                [
                    new(35, 25),
                    new(55, 35),
                    new(70, 55),
                    new(82, 80),
                    new(90, 100)
                ]
            }
        ],
        ["均衡"] =
        [
            new FanCurveRule
            {
                ControlId = "*",
                TempSource = "Max(CPU,GPU)",
                HysteresisC = 3f,
                MaxStepPerSec = 15f,
                Points =
                [
                    new(35, 30),
                    new(50, 45),
                    new(65, 65),
                    new(78, 85),
                    new(88, 100)
                ]
            }
        ],
        ["性能"] =
        [
            new FanCurveRule
            {
                ControlId = "*",
                TempSource = "Max(CPU,GPU)",
                HysteresisC = 2f,
                MaxStepPerSec = 25f,
                Points =
                [
                    new(30, 45),
                    new(45, 60),
                    new(60, 80),
                    new(75, 100)
                ]
            }
        ],
        ["全速"] =
        [
            new FanCurveRule
            {
                ControlId = "*",
                TempSource = "Max(CPU,GPU)",
                HysteresisC = 2f,
                MaxStepPerSec = 50f,
                Points =
                [
                    new(20, 100),
                    new(90, 100)
                ]
            }
        ]
    };
}
