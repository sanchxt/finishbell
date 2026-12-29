namespace Finishbell.Render;

/// <summary>
/// A damped spring solved in closed form. Velocity survives retargeting, so any animation can be
/// interrupted mid-flight without a visible seam, and the result does not depend on frame rate.
/// </summary>
struct Spring
{
    public double X, V, Target;
    double _w, _z;

    public Spring(double x, double response = 0.4, double damping = 0.8)
    {
        X = Target = x; V = 0; _w = 0; _z = 0;
        Tune(response, damping);
    }

    /// <param name="response">Seconds the motion roughly takes.</param>
    /// <param name="damping">1 settles without overshoot; lower is bouncier.</param>
    public void Tune(double response, double damping) { _w = 2 * Math.PI / response; _z = damping; }

    public void To(double target, double response, double damping) { Target = target; Tune(response, damping); }
    public void Snap(double x) { X = Target = x; V = 0; }

    /// <returns>True while still moving.</returns>
    public bool Step(double dt, double eps = 0.002)
    {
        double x0 = X - Target;
        if (Math.Abs(x0) < eps && Math.Abs(V) < eps * 20) { X = Target; V = 0; return false; }
        if (_z >= 0.9999)
        {
            double e = Math.Exp(-_w * dt), c = V + _w * x0;
            X = Target + (x0 + c * dt) * e;
            V = (V - _w * c * dt) * e;
        }
        else
        {
            double wd = _w * Math.Sqrt(1 - _z * _z), a = _z * _w, e = Math.Exp(-a * dt);
            double s = Math.Sin(wd * dt), k = Math.Cos(wd * dt), b = (V + a * x0) / wd;
            X = Target + e * (x0 * k + b * s);
            V = e * (V * k - (a * b + wd * x0) * s);
        }
        return true;
    }

    public static implicit operator float(Spring s) => (float)s.X;
}
