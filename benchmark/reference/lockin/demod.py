"""Fit the four regressors with modified Gram-Schmidt QR."""
import json
import math
import sys


def estimate(samples):
    rows = [(t, value) for t, value in enumerate(samples) if value is not None]
    if len(rows) < 4:
        return None
    design = [(1, t, [1, 0, -1, 0][t % 4], [0, 1, 0, -1][t % 4]) for t, _ in rows]
    orthogonal = []
    upper = [[0.0] * 4 for _ in range(4)]
    for j, values in enumerate(zip(*design)):
        residual = list(values)
        for k, unit in enumerate(orthogonal):
            upper[k][j] = sum(x*y for x, y in zip(unit, residual))
            residual = [x-upper[k][j]*y for x, y in zip(residual, unit)]
        norm = math.sqrt(sum(x*x for x in residual))
        if norm < 1e-10:
            return None
        upper[j][j] = norm
        orthogonal.append([x/norm for x in residual])
    solution = [sum(y*q for (_, y), q in zip(rows, col)) for col in orthogonal]
    for j in reversed(range(4)):
        solution[j] = (solution[j]-sum(upper[j][k]*solution[k] for k in range(j+1, 4))) / upper[j][j]
    i, q = solution[2:]
    return {"i": i, "q": q, "amplitude": math.hypot(i, q)}


for line in sys.stdin:
    print(json.dumps(estimate(json.loads(line)["samples"])))
