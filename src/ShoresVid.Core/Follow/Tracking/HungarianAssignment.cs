namespace ShoresVid.Core.Follow;

/// <summary>
/// Deterministic Hungarian (Kuhn-Munkres) minimum-cost assignment for a rectangular cost matrix.
/// Rows are tracks, columns are detections; padded to square with the supplied unassignable cost.
/// Equal costs resolve by row, then column order so the same input always produces the same
/// assignment. Pure arithmetic; no dependency.
/// </summary>
internal static class HungarianAssignment
{
    private const double Epsilon = 1e-12;

    public static int[] Solve(double[,] costs, double unassignableCost)
    {
        var rows = costs.GetLength(0);
        var cols = costs.GetLength(1);
        var assignment = new int[rows];
        Array.Fill(assignment, -1);
        if (rows == 0 || cols == 0)
            return assignment;

        var n = Math.Max(rows, cols);
        // 1-indexed square cost matrix.
        var a = new double[n + 1, n + 1];
        for (var i = 1; i <= n; i++)
        for (var j = 1; j <= n; j++)
            a[i, j] = i <= rows && j <= cols ? costs[i - 1, j - 1] : unassignableCost;

        var u = new double[n + 1];
        var v = new double[n + 1];
        var p = new int[n + 1];
        var way = new int[n + 1];

        for (var i = 1; i <= n; i++)
        {
            p[0] = i;
            var j0 = 0;
            var minv = new double[n + 1];
            var used = new bool[n + 1];
            Array.Fill(minv, double.PositiveInfinity);

            do
            {
                used[j0] = true;
                var i0 = p[j0];
                var j1 = 0;
                var delta = double.PositiveInfinity;

                for (var j = 1; j <= n; j++)
                {
                    if (used[j])
                        continue;

                    var cur = a[i0, j] - u[i0] - v[j];
                    if (cur < minv[j] - Epsilon)
                    {
                        minv[j] = cur;
                        way[j] = j0;
                    }

                    if (minv[j] < delta - Epsilon)
                    {
                        delta = minv[j];
                        j1 = j;
                    }
                }

                for (var j = 0; j <= n; j++)
                {
                    if (used[j])
                    {
                        u[p[j]] += delta;
                        v[j] -= delta;
                    }
                    else if (j > 0)
                    {
                        minv[j] -= delta;
                    }
                }

                j0 = j1;
            } while (p[j0] != 0);

            do
            {
                var j1 = way[j0];
                p[j0] = p[j1];
                j0 = j1;
            } while (j0 != 0);
        }

        for (var j = 1; j <= n; j++)
        {
            var row = p[j] - 1;
            var col = j - 1;
            if (row >= 0 && row < rows && col >= 0 && col < cols &&
                costs[row, col] < unassignableCost * 0.5)
            {
                assignment[row] = col;
            }
        }

        return assignment;
    }
}
