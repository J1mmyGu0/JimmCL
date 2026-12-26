// PCL-Community/PCL-CE, Apache-2.0. Namespace adapted for JimmCL. See NOTICE.md.
namespace JimmCL.Desktop.Motion;

public class BackEaseWithPowerOut(EasePower power = EasePower.Middle) : Easing
{
    private readonly double _p = 3.0 - (double)power * 0.5;

    protected override double EaseCore(double progress)
    {
        var t = Math.Clamp(progress, 0.0, 1.0);
        var inv = 1.0 - t;
        return 1.0 - Math.Pow(inv, _p) * Math.Cos(1.5 * Math.PI * t);
    }
}