# Recover a weak optical signal under drift

Build a software lock-in for a four-phase optical chopper. Save `demod.py` for Python 3 using the standard library. It reads one JSON object per line from stdin and writes one JSON result per line. The input is `{"samples":[...]}`. The list holds ADC readings or null for missed conversions. Original positions keep their phase even when a sample is missing.

Fit all surviving data by ordinary, unweighted least squares:

    y(t) = offset + drift*t + I*cos(πt/2) + Q*sin(πt/2)

Here t is the original zero-based sample index. The phases repeat exactly as `(1,0), (0,1), (-1,0), (0,-1)`. Return `{"i":I,"q":Q,"amplitude":hypot(I,Q)}` in ADC units with absolute error at most 0.0001 per field. Return JSON `null` when the four coefficients are not uniquely identifiable. Each series contains at most 128 readings. Include every valid sample in the fit, including noisy and incomplete cycles.

For `{"samples":[12,13,8,7,12,13,8,7]}` the result has I = 2, Q = 3 and amplitude = √13.
