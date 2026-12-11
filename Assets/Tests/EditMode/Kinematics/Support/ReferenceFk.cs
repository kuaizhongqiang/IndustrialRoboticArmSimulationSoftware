using System;
using RoboSim.Core.Numerics;
using RoboSim.Robot.Model.Abstractions;

namespace RoboSim.Tests.EditMode.Kinematics.Support
{
    /// <summary>
    /// Independent URDF-style forward kinematics used to validate the production solver.
    /// Deliberately re-implements matrix/quaternion math instead of calling solver or Pose helpers.
    /// </summary>
    public static class ReferenceFk
    {
        public static Pose Flange(IRobotModel model, JointVector joints)
        {
            double[,] transform = Identity();
            for (int i = 0; i < 6; i++)
            {
                JointDescriptor joint = model.Joints[i];
                transform = Multiply(transform, Static(joint.Origin, joint.OriginRotation));
                transform = Multiply(transform, AxisAngle(joint.Axis, joints[i]));
            }
            transform = Multiply(transform, Static(model.Flange.Position, model.Flange.Rotation));
            return ToPose(transform);
        }

        public static Pose Tcp(IRobotModel model, JointVector joints)
        {
            Pose flange = Flange(model, joints);
            double[,] transform = Multiply(
                Static(flange.Position, flange.Rotation),
                Static(model.Tool.FlangeToTcp.Position, model.Tool.FlangeToTcp.Rotation));
            return ToPose(transform);
        }

        public static double PositionError(Pose a, Pose b) => (a.Position - b.Position).Length;

        public static double RotationAngle(double[,] a, double[,] b)
        {
            // R = A^T B; atan2 of the skew part stays accurate for tiny angles.
            double r00 = 0d, r01 = 0d, r02 = 0d;
            double r10 = 0d, r11 = 0d, r12 = 0d;
            double r20 = 0d, r21 = 0d, r22 = 0d;
            for (int k = 0; k < 3; k++)
            {
                r00 += a[k, 0] * b[k, 0];
                r01 += a[k, 0] * b[k, 1];
                r02 += a[k, 0] * b[k, 2];
                r10 += a[k, 1] * b[k, 0];
                r11 += a[k, 1] * b[k, 1];
                r12 += a[k, 1] * b[k, 2];
                r20 += a[k, 2] * b[k, 0];
                r21 += a[k, 2] * b[k, 1];
                r22 += a[k, 2] * b[k, 2];
            }

            double sine = 0.5d * Math.Sqrt(
                (r21 - r12) * (r21 - r12) +
                (r02 - r20) * (r02 - r20) +
                (r10 - r01) * (r10 - r01));
            double cosine = 0.5d * (r00 + r11 + r22 - 1d);
            return Math.Atan2(sine, cosine);
        }

        public static double RotationAngle(Pose a, Pose b) =>
            RotationAngle(MatrixFromQuaternion(a.Rotation), MatrixFromQuaternion(b.Rotation));

        public static double[,] MatrixFromPose(Pose pose) => Static(pose.Position, pose.Rotation);

        public static double[,] Identity()
        {
            return new double[,]
            {
                { 1d, 0d, 0d, 0d },
                { 0d, 1d, 0d, 0d },
                { 0d, 0d, 1d, 0d },
                { 0d, 0d, 0d, 1d },
            };
        }

        public static double[,] Multiply(double[,] a, double[,] b)
        {
            var result = new double[4, 4];
            for (int row = 0; row < 4; row++)
            {
                for (int col = 0; col < 4; col++)
                {
                    double sum = 0d;
                    for (int k = 0; k < 4; k++) sum += a[row, k] * b[k, col];
                    result[row, col] = sum;
                }
            }
            return result;
        }

        public static double[,] Static(Double3 position, QuaternionD rotation)
        {
            double[,] rotationMatrix = MatrixFromQuaternion(rotation);
            rotationMatrix[0, 3] = position.X;
            rotationMatrix[1, 3] = position.Y;
            rotationMatrix[2, 3] = position.Z;
            return rotationMatrix;
        }

        public static double[,] AxisAngle(Double3 axis, double angle)
        {
            double norm = Math.Sqrt(axis.X * axis.X + axis.Y * axis.Y + axis.Z * axis.Z);
            double x = axis.X / norm;
            double y = axis.Y / norm;
            double z = axis.Z / norm;
            double c = Math.Cos(angle);
            double s = Math.Sin(angle);
            double t = 1d - c;

            var m = new double[4, 4];
            m[0, 0] = t * x * x + c;
            m[0, 1] = t * x * y - s * z;
            m[0, 2] = t * x * z + s * y;
            m[1, 0] = t * x * y + s * z;
            m[1, 1] = t * y * y + c;
            m[1, 2] = t * y * z - s * x;
            m[2, 0] = t * x * z - s * y;
            m[2, 1] = t * y * z + s * x;
            m[2, 2] = t * z * z + c;
            m[3, 3] = 1d;
            return m;
        }

        public static double[,] MatrixFromQuaternion(QuaternionD q)
        {
            double x2 = q.X + q.X, y2 = q.Y + q.Y, z2 = q.Z + q.Z;
            double xx = q.X * x2, xy = q.X * y2, xz = q.X * z2;
            double yy = q.Y * y2, yz = q.Y * z2, zz = q.Z * z2;
            double wx = q.W * x2, wy = q.W * y2, wz = q.W * z2;

            return new double[,]
            {
                { 1d - (yy + zz), xy - wz, xz + wy, 0d },
                { xy + wz, 1d - (xx + zz), yz - wx, 0d },
                { xz - wy, yz + wx, 1d - (xx + yy), 0d },
                { 0d, 0d, 0d, 1d },
            };
        }

        public static Pose ToPose(double[,] m)
        {
            var position = new Double3(m[0, 3], m[1, 3], m[2, 3]);
            return new Pose(position, QuaternionFromMatrix(m));
        }

        public static QuaternionD QuaternionFromMatrix(double[,] m)
        {
            double trace = m[0, 0] + m[1, 1] + m[2, 2];
            double x, y, z, w;
            if (trace > 0d)
            {
                double s = Math.Sqrt(trace + 1d) * 2d;
                w = 0.25 * s;
                x = (m[2, 1] - m[1, 2]) / s;
                y = (m[0, 2] - m[2, 0]) / s;
                z = (m[1, 0] - m[0, 1]) / s;
            }
            else if (m[0, 0] > m[1, 1] && m[0, 0] > m[2, 2])
            {
                double s = Math.Sqrt(1d + m[0, 0] - m[1, 1] - m[2, 2]) * 2d;
                w = (m[2, 1] - m[1, 2]) / s;
                x = 0.25 * s;
                y = (m[0, 1] + m[1, 0]) / s;
                z = (m[0, 2] + m[2, 0]) / s;
            }
            else if (m[1, 1] > m[2, 2])
            {
                double s = Math.Sqrt(1d + m[1, 1] - m[0, 0] - m[2, 2]) * 2d;
                w = (m[0, 2] - m[2, 0]) / s;
                x = (m[0, 1] + m[1, 0]) / s;
                y = 0.25 * s;
                z = (m[1, 2] + m[2, 1]) / s;
            }
            else
            {
                double s = Math.Sqrt(1d + m[2, 2] - m[0, 0] - m[1, 1]) * 2d;
                w = (m[1, 0] - m[0, 1]) / s;
                x = (m[0, 2] + m[2, 0]) / s;
                y = (m[1, 2] + m[2, 1]) / s;
                z = 0.25 * s;
            }

            double norm = Math.Sqrt(x * x + y * y + z * z + w * w);
            return new QuaternionD(x / norm, y / norm, z / norm, w / norm);
        }
    }
}
