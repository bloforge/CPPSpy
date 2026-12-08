namespace CppSpy.Core.Assets;

internal sealed class VorbisMdct
{
    private readonly int _coefficients;
    private readonly int _points;
    private readonly double[] _preCos;
    private readonly double[] _preSin;
    private readonly double[] _postCos;
    private readonly double[] _postSin;
    private readonly double[] _twiddleCos;
    private readonly double[] _twiddleSin;
    private readonly int[] _bitReverse;
    private readonly double[] _re;
    private readonly double[] _im;
    private readonly double[] _dct;

    public VorbisMdct(int blockSize)
    {
        _coefficients = blockSize / 2;
        _points = _coefficients / 2;
        _preCos = new double[_points];
        _preSin = new double[_points];
        _postCos = new double[_points];
        _postSin = new double[_points];
        for (int m = 0; m < _points; m++)
        {
            double angle = Math.PI * (4 * m + 1) / (4.0 * _coefficients);
            _preCos[m] = Math.Cos(angle);
            _preSin[m] = Math.Sin(angle);
            double postAngle = Math.PI * m / _coefficients;
            _postCos[m] = Math.Cos(postAngle);
            _postSin[m] = Math.Sin(postAngle);
        }
        _twiddleCos = new double[_points / 2];
        _twiddleSin = new double[_points / 2];
        for (int k = 0; k < _points / 2; k++)
        {
            double angle = -2 * Math.PI * k / _points;
            _twiddleCos[k] = Math.Cos(angle);
            _twiddleSin[k] = Math.Sin(angle);
        }
        _bitReverse = new int[_points];
        int bits = VorbisBitReader.Ilog((uint)_points) - 1;
        for (int i = 0; i < _points; i++)
        {
            int reversed = 0;
            for (int b = 0; b < bits; b++) reversed |= ((i >> b) & 1) << (bits - 1 - b);
            _bitReverse[i] = reversed;
        }
        _re = new double[_points];
        _im = new double[_points];
        _dct = new double[_coefficients];
    }

    public void Inverse(ReadOnlySpan<float> coefficients, Span<float> output)
    {
        for (int i = 0; i < _coefficients; i++) _dct[i] = coefficients[i];
        DctIV(_dct);
        int n = _coefficients;
        for (int i = 0; i < 2 * n; i++)
        {
            int m = i + n / 2;
            double value = m < n ? _dct[m] : m < 2 * n ? -_dct[2 * n - 1 - m] : -_dct[m - 2 * n];
            output[i] = (float)value;
        }
    }

    private void DctIV(double[] x)
    {
        int n = _coefficients;
        for (int m = 0; m < _points; m++)
        {
            double a = x[2 * m];
            double b = x[n - 1 - 2 * m];
            _re[_bitReverse[m]] = a * _preCos[m] + b * _preSin[m];
            _im[_bitReverse[m]] = b * _preCos[m] - a * _preSin[m];
        }
        Transform();
        for (int k = 0; k < _points; k++)
        {
            double re = _re[k];
            double im = _im[k];
            x[2 * k] = re * _postCos[k] + im * _postSin[k];
            x[n - 1 - 2 * k] = -(im * _postCos[k] - re * _postSin[k]);
        }
    }

    private void Transform()
    {
        int size = _points;
        for (int span = 2; span <= size; span <<= 1)
        {
            int half = span >> 1;
            int step = size / span;
            for (int start = 0; start < size; start += span)
            {
                for (int k = 0; k < half; k++)
                {
                    int twiddle = k * step;
                    double cos = _twiddleCos[twiddle % (size / 2)];
                    double sin = _twiddleSin[twiddle % (size / 2)];
                    if (twiddle >= size / 2)
                    {
                        cos = -cos;
                        sin = -sin;
                    }
                    int even = start + k;
                    int odd = even + half;
                    double tr = _re[odd] * cos - _im[odd] * sin;
                    double ti = _re[odd] * sin + _im[odd] * cos;
                    _re[odd] = _re[even] - tr;
                    _im[odd] = _im[even] - ti;
                    _re[even] += tr;
                    _im[even] += ti;
                }
            }
        }
    }
}
