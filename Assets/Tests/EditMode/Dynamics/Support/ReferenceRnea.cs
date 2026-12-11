using System;
using RoboSim.Core.Numerics;
using RoboSim.Robot.Dynamics.Abstractions;
using RoboSim.Robot.Model.Abstractions;

namespace RoboSim.Tests.EditMode.Dynamics.Support
{
    /// <summary>
    /// Independent world-frame Newton-Euler implementation using homogeneous 4x4 transforms.
    /// It deliberately shares no math helpers with production dynamics, so U-11 compares two
    /// different formulations rather than one implementation with two entry points.
    /// </summary>
    public static class ReferenceRnea
    {
        private const int Links = 6;

        /// <summary>Returns joint torques (N·m) in J1..J6 order.</summary>
        public static double[] Compute(
            IRobotModel model,
            JointVector joints,
            JointVector velocities,
            JointVector accelerations,
            PayloadState payload,
            double gravityX,
            double gravityY,
            double gravityZ)
        {
            var position = new double[Links + 1][];
            var rotation = new double[Links + 1][,];
            var axis = new double[Links][];
            var linkInertia = new double[Links + 1][,];
            var comWorld = new double[Links + 1][];

            position[0] = new double[3];
            rotation[0] = Identity3();

            double[,] parentRotation = rotation[0];
            double[] parentPosition = position[0];

            for (int index = 0; index < Links; index++)
            {
                JointDescriptor joint = model.Joints[index];
                LinkInertia link = model.Links[index + 1];

                double[,] originRotation = QuaternionToMatrix(joint.OriginRotation);
                double[] origin = Vector(joint.Origin);
                double[] axisLocal = Vector(joint.Axis.Normalized());

                double[,] frameRotation = Multiply3(parentRotation, originRotation);
                double[] axisWorld = Multiply3Vector(frameRotation, axisLocal);
                axis[index] = axisWorld;

                double[] originWorld = Add(Multiply3Vector(parentRotation, origin), parentPosition);
                double[,] linkRotation = Multiply3(frameRotation, AxisAngle(axisLocal, joints[index]));

                position[index + 1] = originWorld;
                rotation[index + 1] = linkRotation;

                double[] localCom = Vector(link.CenterOfMass);
                comWorld[index + 1] = Add(originWorld, Multiply3Vector(linkRotation, localCom));
                linkInertia[index + 1] = Multiply3(
                    Multiply3(linkRotation, Matrix(link.Inertia)),
                    Transpose3(linkRotation));

                parentRotation = linkRotation;
                parentPosition = originWorld;
            }

            var omega = new double[Links + 1][];
            var alpha = new double[Links + 1][];
            var acceleration = new double[Links + 1][];
            var force = new double[Links + 1][];
            var moment = new double[Links + 1][];

            omega[0] = new double[3];
            alpha[0] = new double[3];
            acceleration[0] = new[] { -gravityX, -gravityY, -gravityZ };

            for (int i = 1; i <= Links; i++)
            {
                double qd = velocities[i - 1];
                double qdd = accelerations[i - 1];

                omega[i] = Add(omega[i - 1], Scale(axis[i - 1], qd));
                alpha[i] = Add(
                    Add(alpha[i - 1], Scale(axis[i - 1], qdd)),
                    Scale(Cross(omega[i - 1], axis[i - 1]), qd));

                double[] displacement = Subtract(position[i], position[i - 1]);
                acceleration[i] = Add(
                    Add(acceleration[i - 1], Cross(alpha[i - 1], displacement)),
                    Cross(omega[i - 1], Cross(omega[i - 1], displacement)));

                double mass = model.Links[i].Mass;
                double[] lever = Subtract(comWorld[i], position[i]);
                double[] comAcceleration = Add(
                    Add(acceleration[i], Cross(alpha[i], lever)),
                    Cross(omega[i], Cross(omega[i], lever)));

                force[i] = Scale(comAcceleration, mass);
                double[] inertiaOmega = Multiply3Vector(linkInertia[i], omega[i]);
                moment[i] = Add(
                    Multiply3Vector(linkInertia[i], alpha[i]),
                    Cross(omega[i], inertiaOmega));
            }

            double[] payloadForce = new double[3];
            double[] payloadPosition = position[Links];
            if (payload.IsAttached && payload.Mass > 0d)
            {
                double[,] tcp = Multiply4(
                    FromRotationTranslation(rotation[Links], position[Links]),
                    Multiply4(
                        FromRotationTranslation(QuaternionToMatrix(model.Flange.Rotation), Vector(model.Flange.Position)),
                        FromRotationTranslation(
                            QuaternionToMatrix(model.Tool.FlangeToTcp.Rotation),
                            Vector(model.Tool.FlangeToTcp.Position))));

                payloadPosition = TransformPoint(tcp, Vector(payload.CenterOfMass));
                double[] lever = Subtract(payloadPosition, position[Links]);
                double[] payloadAcceleration = Add(
                    Add(acceleration[Links], Cross(alpha[Links], lever)),
                    Cross(omega[Links], Cross(omega[Links], lever)));
                payloadForce = Scale(payloadAcceleration, payload.Mass);
            }

            var torque = new double[Links];
            double[] nextForce = payloadForce;
            double[] nextMoment = new double[3];
            for (int i = Links; i >= 1; i--)
            {
                double[] childForce = nextForce;
                double[] childPosition = i < Links ? position[i + 1] : payloadPosition;

                double[] currentForce = Add(force[i], childForce);
                double[] currentMoment = Add(moment[i], nextMoment);
                currentMoment = Add(currentMoment,
                    Cross(Subtract(comWorld[i], position[i]), force[i]));
                currentMoment = Add(currentMoment,
                    Cross(Subtract(childPosition, position[i]), childForce));

                torque[i - 1] = Dot(currentMoment, axis[i - 1]);
                nextForce = currentForce;
                nextMoment = currentMoment;
            }

            return torque;
        }

        private static double[] Vector(Double3 value) => new[] { value.X, value.Y, value.Z };

        private static double[,] Matrix(Matrix3 value) => new[,]
        {
            { value[0, 0], value[0, 1], value[0, 2] },
            { value[1, 0], value[1, 1], value[1, 2] },
            { value[2, 0], value[2, 1], value[2, 2] },
        };

        private static double[,] Identity3() => new double[,]
        {
            { 1d, 0d, 0d },
            { 0d, 1d, 0d },
            { 0d, 0d, 1d },
        };

        private static double[,] Identity4() => new double[,]
        {
            { 1d, 0d, 0d, 0d },
            { 0d, 1d, 0d, 0d },
            { 0d, 0d, 1d, 0d },
            { 0d, 0d, 0d, 1d },
        };

        private static double[,] QuaternionToMatrix(QuaternionD quaternion)
        {
            QuaternionD q = quaternion.Normalized();
            double x = q.X, y = q.Y, z = q.Z, w = q.W;
            return new double[,]
            {
                { 1d - 2d * (y * y + z * z), 2d * (x * y - w * z), 2d * (x * z + w * y) },
                { 2d * (x * y + w * z), 1d - 2d * (x * x + z * z), 2d * (y * z - w * x) },
                { 2d * (x * z - w * y), 2d * (y * z + w * x), 1d - 2d * (x * x + y * y) },
            };
        }

        private static double[,] AxisAngle(double[] unitAxis, double angle)
        {
            double c = Math.Cos(angle);
            double s = Math.Sin(angle);
            double t = 1d - c;
            double x = unitAxis[0], y = unitAxis[1], z = unitAxis[2];
            return new double[,]
            {
                { t * x * x + c, t * x * y - s * z, t * x * z + s * y },
                { t * x * y + s * z, t * y * y + c, t * y * z - s * x },
                { t * x * z - s * y, t * y * z + s * x, t * z * z + c },
            };
        }

        private static double[,] Multiply3(double[,] a, double[,] b)
        {
            var result = new double[3, 3];
            for (int row = 0; row < 3; row++)
            {
                for (int column = 0; column < 3; column++)
                {
                    result[row, column] = a[row, 0] * b[0, column]
                                          + a[row, 1] * b[1, column]
                                          + a[row, 2] * b[2, column];
                }
            }
            return result;
        }

        private static double[] Multiply3Vector(double[,] matrix, double[] value) => new[]
        {
            matrix[0, 0] * value[0] + matrix[0, 1] * value[1] + matrix[0, 2] * value[2],
            matrix[1, 0] * value[0] + matrix[1, 1] * value[1] + matrix[1, 2] * value[2],
            matrix[2, 0] * value[0] + matrix[2, 1] * value[1] + matrix[2, 2] * value[2],
        };

        private static double[,] Transpose3(double[,] value) => new[,]
        {
            { value[0, 0], value[1, 0], value[2, 0] },
            { value[0, 1], value[1, 1], value[2, 1] },
            { value[0, 2], value[1, 2], value[2, 2] },
        };

        private static double[,] FromRotationTranslation(double[,] rotation, double[] translation) => new[,]
        {
            { rotation[0, 0], rotation[0, 1], rotation[0, 2], translation[0] },
            { rotation[1, 0], rotation[1, 1], rotation[1, 2], translation[1] },
            { rotation[2, 0], rotation[2, 1], rotation[2, 2], translation[2] },
            { 0d, 0d, 0d, 1d },
        };

        private static double[,] Multiply4(double[,] a, double[,] b)
        {
            var result = new double[4, 4];
            for (int row = 0; row < 4; row++)
            {
                for (int column = 0; column < 4; column++)
                {
                    double sum = 0d;
                    for (int k = 0; k < 4; k++)
                    {
                        sum += a[row, k] * b[k, column];
                    }
                    result[row, column] = sum;
                }
            }
            return result;
        }

        private static double[] TransformPoint(double[,] transform, double[] point) => new[]
        {
            transform[0, 0] * point[0] + transform[0, 1] * point[1] + transform[0, 2] * point[2] + transform[0, 3],
            transform[1, 0] * point[0] + transform[1, 1] * point[1] + transform[1, 2] * point[2] + transform[1, 3],
            transform[2, 0] * point[0] + transform[2, 1] * point[1] + transform[2, 2] * point[2] + transform[2, 3],
        };

        private static double[] Add(double[] a, double[] b) => new[] { a[0] + b[0], a[1] + b[1], a[2] + b[2] };

        private static double[] Subtract(double[] a, double[] b) => new[] { a[0] - b[0], a[1] - b[1], a[2] - b[2] };

        private static double[] Scale(double[] value, double factor) =>
            new[] { value[0] * factor, value[1] * factor, value[2] * factor };

        private static double Dot(double[] a, double[] b) => a[0] * b[0] + a[1] * b[1] + a[2] * b[2];

        private static double[] Cross(double[] a, double[] b) => new[]
        {
            a[1] * b[2] - a[2] * b[1],
            a[2] * b[0] - a[0] * b[2],
            a[0] * b[1] - a[1] * b[0],
        };
    }
}
