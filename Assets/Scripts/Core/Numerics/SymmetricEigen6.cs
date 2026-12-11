using System;

namespace RoboSim.Core.Numerics
{
    /// <summary>
    /// Deterministic cyclic Jacobi eigendecomposition for a 6x6 real symmetric matrix.
    /// Used for manipulability and condition number without external SVD dependencies.
    /// </summary>
    public static class SymmetricEigen6
    {
        /// <summary>Matrix dimension.</summary>
        public const int Size = 6;
        private const int Total = Size * Size;
        private const int MaxSweeps = 50;

        /// <summary>
        /// Diagonalizes a row-major symmetric matrix in place and writes its eigenvalues
        /// sorted in descending order. The matrix buffer is overwritten.
        /// </summary>
        public static void Decompose(Span<double> matrix, Span<double> eigenvalues)
        {
            if (matrix.Length < Total)
            {
                throw new ArgumentException("Matrix buffer must hold 36 values.", nameof(matrix));
            }
            if (eigenvalues.Length < Size)
            {
                throw new ArgumentException("Eigenvalue buffer must hold 6 values.", nameof(eigenvalues));
            }

            double scale = 0d;
            for (int i = 0; i < Total; i++)
            {
                double value = Math.Abs(matrix[i]);
                if (value > scale) scale = value;
            }
            double tolerance = 1e-30 * Math.Max(1d, scale * scale);

            for (int sweep = 0; sweep < MaxSweeps; sweep++)
            {
                double offDiagonal = 0d;
                for (int p = 0; p < Size - 1; p++)
                {
                    for (int q = p + 1; q < Size; q++)
                    {
                        double value = matrix[p * Size + q];
                        offDiagonal += value * value;
                    }
                }
                if (offDiagonal <= tolerance) break;

                for (int p = 0; p < Size - 1; p++)
                {
                    for (int q = p + 1; q < Size; q++)
                    {
                        int pq = p * Size + q;
                        double apq = matrix[pq];
                        if (Math.Abs(apq) <= 1e-18 * Math.Max(1d, scale)) continue;

                        double app = matrix[p * Size + p];
                        double aqq = matrix[q * Size + q];
                        double tau = (aqq - app) / (2d * apq);
                        double t = tau >= 0d
                            ? 1d / (tau + Math.Sqrt(1d + tau * tau))
                            : -1d / (-tau + Math.Sqrt(1d + tau * tau));
                        double c = 1d / Math.Sqrt(1d + t * t);
                        double s = t * c;

                        matrix[p * Size + p] = app - t * apq;
                        matrix[q * Size + q] = aqq + t * apq;
                        matrix[pq] = 0d;
                        matrix[q * Size + p] = 0d;

                        for (int k = 0; k < Size; k++)
                        {
                            if (k == p || k == q) continue;
                            double akp = matrix[k * Size + p];
                            double akq = matrix[k * Size + q];
                            double newKp = c * akp - s * akq;
                            double newKq = s * akp + c * akq;
                            matrix[k * Size + p] = newKp;
                            matrix[p * Size + k] = newKp;
                            matrix[k * Size + q] = newKq;
                            matrix[q * Size + k] = newKq;
                        }
                    }
                }
            }

            for (int i = 0; i < Size; i++)
            {
                eigenvalues[i] = matrix[i * Size + i];
            }

            // Insertion sort, descending; six elements keeps this deterministic and cheap.
            for (int i = 1; i < Size; i++)
            {
                double key = eigenvalues[i];
                int j = i - 1;
                while (j >= 0 && eigenvalues[j] < key)
                {
                    eigenvalues[j + 1] = eigenvalues[j];
                    j--;
                }
                eigenvalues[j + 1] = key;
            }
        }
    }
}
