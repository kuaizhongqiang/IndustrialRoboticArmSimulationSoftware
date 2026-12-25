using System;
using RoboSim.Core.Numerics;
using RoboSim.World.Collision.Abstractions;

namespace RoboSim.World.Collision
{
    /// <summary>
    /// Pure-math narrow-phase primitives for the CPU collision backend (M05, stage D / #128).
    /// Supports Box/Capsule/Sphere pairs with double precision and returns penetration depth plus
    /// a normal pointing from B toward A (the separation direction for A), matching the Unity
    /// backend's <c>Physics.ComputePenetration</c> convention. Allocation-free.
    /// </summary>
    internal static class CollisionPrimitives
    {
        private const double Epsilon = 1e-12;

        /// <summary>World-space primitive built once per query from a local shape and a pose.</summary>
        internal readonly struct WorldPrimitive
        {
            internal readonly CollisionShapeKind Kind;
            internal readonly Double3 Center;
            internal readonly QuaternionD Rotation;
            internal readonly Double3 HalfExtents;
            internal readonly double Radius;
            internal readonly Double3 Axis;
            internal readonly double HalfSegment;
            internal readonly double BoundingRadius;

            internal WorldPrimitive(in CollisionShape shape, in Pose pose)
            {
                Kind = shape.Kind;
                Center = pose.TransformPoint(shape.Center);
                Rotation = pose.Rotation;
                double hx = Math.Abs(shape.Size.X) * 0.5d;
                double hy = Math.Abs(shape.Size.Y) * 0.5d;
                double hz = Math.Abs(shape.Size.Z) * 0.5d;
                HalfExtents = new Double3(hx, hy, hz);
                Radius = shape.Radius;
                Double3 localAxis = shape.Axis == 0 ? Double3.UnitX
                    : shape.Axis == 1 ? Double3.UnitY : Double3.UnitZ;
                Axis = shape.Kind == CollisionShapeKind.Capsule
                    ? pose.Rotation.Rotate(localAxis)
                    : Double3.UnitX;
                HalfSegment = shape.Kind == CollisionShapeKind.Capsule
                    ? Math.Max(0d, shape.Height * 0.5d - shape.Radius)
                    : 0d;
                switch (shape.Kind)
                {
                    case CollisionShapeKind.Box:
                        BoundingRadius = Math.Sqrt(hx * hx + hy * hy + hz * hz);
                        break;
                    case CollisionShapeKind.Capsule:
                        BoundingRadius = HalfSegment + shape.Radius;
                        break;
                    default:
                        BoundingRadius = shape.Radius;
                        break;
                }
            }
        }

        /// <summary>
        /// Computes penetration between two world primitives.
        /// </summary>
        /// <param name="a">Primitive A (robot link or first self-collision link).</param>
        /// <param name="b">Primitive B (scene object or second robot link).</param>
        /// <param name="depth">Penetration depth in meters; zero when returning false.</param>
        /// <param name="normal">Unit normal pointing from B toward A.</param>
        /// <param name="pointOnB">Approximate contact point on B's surface (world, m).</param>
        /// <returns>True when the shapes overlap with positive depth.</returns>
        internal static bool TryComputeContact(
            in WorldPrimitive a,
            in WorldPrimitive b,
            out double depth,
            out Double3 normal,
            out Double3 pointOnB)
        {
            Double3 delta = a.Center - b.Center;
            double maxDistance = a.BoundingRadius + b.BoundingRadius;
            if (delta.LengthSquared > maxDistance * maxDistance)
            {
                depth = 0d;
                normal = default;
                pointOnB = default;
                return false;
            }

            switch (a.Kind)
            {
                case CollisionShapeKind.Sphere:
                    switch (b.Kind)
                    {
                        case CollisionShapeKind.Sphere:
                            return SphereSphere(a, b, out depth, out normal, out pointOnB);
                        case CollisionShapeKind.Box:
                            return SphereBox(a, b, out depth, out normal, out pointOnB);
                        default:
                            return SphereCapsule(a, b, out depth, out normal, out pointOnB);
                    }
                case CollisionShapeKind.Box:
                    switch (b.Kind)
                    {
                        case CollisionShapeKind.Sphere:
                        {
                            if (!SphereBox(b, a, out depth, out Double3 fromAToB, out _))
                            {
                                normal = default;
                                pointOnB = default;
                                return false;
                            }
                            normal = -fromAToB;
                            pointOnB = b.Center + normal * b.Radius;
                            return true;
                        }
                        case CollisionShapeKind.Box:
                            return BoxBox(a, b, out depth, out normal, out pointOnB);
                        default:
                        {
                            if (!CapsuleBox(b, a, out depth, out Double3 fromBoxAToCapsuleB,
                                    out _, out Double3 pointOnCapsule))
                            {
                                normal = default;
                                pointOnB = default;
                                return false;
                            }
                            normal = -fromBoxAToCapsuleB;
                            pointOnB = pointOnCapsule;
                            return true;
                        }
                    }
                default:
                    switch (b.Kind)
                    {
                        case CollisionShapeKind.Sphere:
                        {
                            if (!SphereCapsule(b, a, out depth, out Double3 fromAToB, out _))
                            {
                                normal = default;
                                pointOnB = default;
                                return false;
                            }
                            normal = -fromAToB;
                            pointOnB = b.Center + normal * b.Radius;
                            return true;
                        }
                        case CollisionShapeKind.Box:
                            return CapsuleBox(a, b, out depth, out normal, out pointOnB, out _);
                        default:
                            return CapsuleCapsule(a, b, out depth, out normal, out pointOnB);
                    }
            }
        }

        private static bool SphereSphere(
            in WorldPrimitive a,
            in WorldPrimitive b,
            out double depth,
            out Double3 normal,
            out Double3 pointOnB)
        {
            Double3 delta = a.Center - b.Center;
            double sum = a.Radius + b.Radius;
            double distanceSquared = delta.LengthSquared;
            if (distanceSquared >= sum * sum)
            {
                depth = 0d;
                normal = default;
                pointOnB = default;
                return false;
            }
            double distance = Math.Sqrt(distanceSquared);
            depth = sum - distance;
            normal = distance > Epsilon ? delta / distance : Double3.UnitX;
            pointOnB = b.Center + normal * b.Radius;
            return true;
        }

        private static bool SphereBox(
            in WorldPrimitive sphere,
            in WorldPrimitive box,
            out double depth,
            out Double3 normal,
            out Double3 pointOnBox)
        {
            Double3 local = box.Rotation.Conjugate.Rotate(sphere.Center - box.Center);
            Double3 h = box.HalfExtents;
            Double3 q = ClampToBox(local, h);
            Double3 diff = local - q;
            double distanceSquared = diff.LengthSquared;
            if (distanceSquared > Epsilon * Epsilon)
            {
                double distance = Math.Sqrt(distanceSquared);
                if (distance >= sphere.Radius)
                {
                    depth = 0d;
                    normal = default;
                    pointOnBox = default;
                    return false;
                }
                depth = sphere.Radius - distance;
                Double3 normalLocal = diff / distance;
                normal = box.Rotation.Rotate(normalLocal);
                pointOnBox = box.Center + box.Rotation.Rotate(q);
                return true;
            }

            // Sphere center is inside the box: separate through the nearest face.
            double marginX = h.X - Math.Abs(local.X);
            double marginY = h.Y - Math.Abs(local.Y);
            double marginZ = h.Z - Math.Abs(local.Z);
            Double3 faceNormal;
            Double3 facePoint;
            double margin;
            if (marginX <= marginY && marginX <= marginZ)
            {
                double sign = local.X >= 0d ? 1d : -1d;
                faceNormal = new Double3(sign, 0d, 0d);
                facePoint = new Double3(sign * h.X, local.Y, local.Z);
                margin = marginX;
            }
            else if (marginY <= marginZ)
            {
                double sign = local.Y >= 0d ? 1d : -1d;
                faceNormal = new Double3(0d, sign, 0d);
                facePoint = new Double3(local.X, sign * h.Y, local.Z);
                margin = marginY;
            }
            else
            {
                double sign = local.Z >= 0d ? 1d : -1d;
                faceNormal = new Double3(0d, 0d, sign);
                facePoint = new Double3(local.X, local.Y, sign * h.Z);
                margin = marginZ;
            }
            depth = sphere.Radius + margin;
            normal = box.Rotation.Rotate(faceNormal);
            pointOnBox = box.Center + box.Rotation.Rotate(facePoint);
            return true;
        }

        private static bool SphereCapsule(
            in WorldPrimitive sphere,
            in WorldPrimitive capsule,
            out double depth,
            out Double3 normal,
            out Double3 pointOnCapsule)
        {
            Double3 p0 = capsule.Center - capsule.Axis * capsule.HalfSegment;
            Double3 p1 = capsule.Center + capsule.Axis * capsule.HalfSegment;
            Double3 closest = ClosestPointOnSegment(sphere.Center, p0, p1);
            Double3 delta = sphere.Center - closest;
            double sum = sphere.Radius + capsule.Radius;
            double distanceSquared = delta.LengthSquared;
            if (distanceSquared >= sum * sum)
            {
                depth = 0d;
                normal = default;
                pointOnCapsule = default;
                return false;
            }
            double distance = Math.Sqrt(distanceSquared);
            depth = sum - distance;
            normal = distance > Epsilon ? delta / distance : AnyPerpendicular(capsule.Axis);
            pointOnCapsule = closest + normal * capsule.Radius;
            return true;
        }

        private static bool CapsuleCapsule(
            in WorldPrimitive a,
            in WorldPrimitive b,
            out double depth,
            out Double3 normal,
            out Double3 pointOnB)
        {
            Double3 a0 = a.Center - a.Axis * a.HalfSegment;
            Double3 a1 = a.Center + a.Axis * a.HalfSegment;
            Double3 b0 = b.Center - b.Axis * b.HalfSegment;
            Double3 b1 = b.Center + b.Axis * b.HalfSegment;
            ClosestPointsOnSegments(a0, a1, b0, b1, out Double3 pA, out Double3 pB);
            Double3 delta = pA - pB;
            double sum = a.Radius + b.Radius;
            double distanceSquared = delta.LengthSquared;
            if (distanceSquared >= sum * sum)
            {
                depth = 0d;
                normal = default;
                pointOnB = default;
                return false;
            }
            double distance = Math.Sqrt(distanceSquared);
            depth = sum - distance;
            normal = distance > Epsilon ? delta / distance : AnyPerpendicular(a.Axis);
            pointOnB = pB + normal * b.Radius;
            return true;
        }

        private static bool CapsuleBox(
            in WorldPrimitive capsule,
            in WorldPrimitive box,
            out double depth,
            out Double3 normalFromBox,
            out Double3 pointOnBox,
            out Double3 pointOnCapsule)
        {
            QuaternionD inverse = box.Rotation.Conjugate;
            Double3 localCenter = inverse.Rotate(capsule.Center - box.Center);
            Double3 localAxis = inverse.Rotate(capsule.Axis);
            Double3 p0 = localCenter - localAxis * capsule.HalfSegment;
            Double3 p1 = localCenter + localAxis * capsule.HalfSegment;
            Double3 h = box.HalfExtents;

            double t;
            double minSdf;
            if (capsule.HalfSegment <= Epsilon)
            {
                t = 0d;
                minSdf = BoxSdf(p0, h);
            }
            else
            {
                // Box SDF is convex, so the minimum over the segment is unimodal and a
                // deterministic golden-section search finds it to machine precision.
                const double InvPhi = 0.6180339887498949d;
                double lo = 0d;
                double hi = 1d;
                double c = hi - InvPhi * (hi - lo);
                double d = lo + InvPhi * (hi - lo);
                Double3 direction = p1 - p0;
                double fc = BoxSdf(p0 + direction * c, h);
                double fd = BoxSdf(p0 + direction * d, h);
                for (int iteration = 0; iteration < 64; iteration++)
                {
                    if (fc < fd)
                    {
                        hi = d;
                        d = c;
                        fd = fc;
                        c = hi - InvPhi * (hi - lo);
                        fc = BoxSdf(p0 + direction * c, h);
                    }
                    else
                    {
                        lo = c;
                        c = d;
                        fc = fd;
                        d = lo + InvPhi * (hi - lo);
                        fd = BoxSdf(p0 + direction * d, h);
                    }
                }
                t = 0.5d * (lo + hi);
                minSdf = BoxSdf(p0 + (p1 - p0) * t, h);
            }

            if (minSdf >= capsule.Radius)
            {
                depth = 0d;
                normalFromBox = default;
                pointOnBox = default;
                pointOnCapsule = default;
                return false;
            }

            depth = capsule.Radius - minSdf;
            Double3 pLocal = p0 + (p1 - p0) * t;
            Double3 normalLocal;
            Double3 boxLocal;
            if (minSdf > 0d)
            {
                Double3 q = ClampToBox(pLocal, h);
                Double3 diff = pLocal - q;
                double length = diff.Length;
                normalLocal = length > Epsilon ? diff / length : AnyPerpendicular(localAxis);
                boxLocal = q;
            }
            else
            {
                // Exact penetration: K = Box - Segment (Minkowski difference) contains the
                // zero displacement vector when the segment intersects the box. The distance
                // from zero to K's boundary is the minimum slack over K's supporting facets
                // (6 box-axis faces + 6 edge x segment facets); the capsule depth is
                // radius + slack, which is exact for deep oblique overlaps (unlike the
                // point-wise signed-distance bound, which underestimates).
                // K holds displacement vectors in the box-centered frame, so the test point is
                // always zero (not the box-local image of the world origin).
                Double3 segmentA = -p1;
                Double3 segmentB = -p0;
                Double3 segmentDirection = segmentB - segmentA;
                double bestSlack = double.PositiveInfinity;
                Double3 bestNormalLocal = Double3.UnitZ;

                void EvaluateFacet(Double3 normal)
                {
                    double boxSupport = Math.Abs(normal.X) * h.X
                        + Math.Abs(normal.Y) * h.Y
                        + Math.Abs(normal.Z) * h.Z;
                    double segmentSupport = Math.Max(
                        Double3.Dot(normal, segmentA), Double3.Dot(normal, segmentB));
                    double slack = boxSupport + segmentSupport;
                    if (slack < bestSlack)
                    {
                        bestSlack = slack;
                        bestNormalLocal = normal;
                    }
                }

                EvaluateFacet(Double3.UnitX);
                EvaluateFacet(-Double3.UnitX);
                EvaluateFacet(Double3.UnitY);
                EvaluateFacet(-Double3.UnitY);
                EvaluateFacet(Double3.UnitZ);
                EvaluateFacet(-Double3.UnitZ);
                for (int axisIndex = 0; axisIndex < 3; axisIndex++)
                {
                    Double3 axisVector = axisIndex == 0
                        ? Double3.UnitX
                        : (axisIndex == 1 ? Double3.UnitY : Double3.UnitZ);
                    Double3 cross = Double3.Cross(axisVector, segmentDirection);
                    double crossLength = cross.Length;
                    if (crossLength <= 1e-9d)
                    {
                        continue;
                    }
                    Double3 candidate = cross / crossLength;
                    EvaluateFacet(candidate);
                    EvaluateFacet(-candidate);
                }

                if (bestSlack < 0d)
                {
                    bestSlack = 0d;
                }
                depth = capsule.Radius + bestSlack;
                normalLocal = bestNormalLocal;
                boxLocal = ClampToBox(pLocal, h);
            }

            normalFromBox = box.Rotation.Rotate(normalLocal);
            pointOnBox = box.Center + box.Rotation.Rotate(boxLocal);
            Double3 deepestWorld = box.Center + box.Rotation.Rotate(pLocal);
            pointOnCapsule = deepestWorld - normalFromBox * capsule.Radius;
            return true;
        }

        private static bool BoxBox(
            in WorldPrimitive a,
            in WorldPrimitive b,
            out double depth,
            out Double3 normalOut,
            out Double3 pointOnB)
        {
            Double3 a0 = a.Rotation.Rotate(Double3.UnitX);
            Double3 a1 = a.Rotation.Rotate(Double3.UnitY);
            Double3 a2 = a.Rotation.Rotate(Double3.UnitZ);
            Double3 b0 = b.Rotation.Rotate(Double3.UnitX);
            Double3 b1 = b.Rotation.Rotate(Double3.UnitY);
            Double3 b2 = b.Rotation.Rotate(Double3.UnitZ);
            Double3 centerDelta = a.Center - b.Center;
            Double3 ha = a.HalfExtents;
            Double3 hb = b.HalfExtents;

            bool separated = false;
            double bestOverlap = double.PositiveInfinity;
            Double3 bestAxis = Double3.UnitX;

            void TestAxis(Double3 rawAxis)
            {
                if (separated)
                {
                    return;
                }
                double lengthSquared = rawAxis.LengthSquared;
                if (lengthSquared < 1e-12d)
                {
                    return;
                }
                Double3 axis = rawAxis / Math.Sqrt(lengthSquared);
                double radiusA = Math.Abs(Double3.Dot(a0, axis)) * ha.X
                    + Math.Abs(Double3.Dot(a1, axis)) * ha.Y
                    + Math.Abs(Double3.Dot(a2, axis)) * ha.Z;
                double radiusB = Math.Abs(Double3.Dot(b0, axis)) * hb.X
                    + Math.Abs(Double3.Dot(b1, axis)) * hb.Y
                    + Math.Abs(Double3.Dot(b2, axis)) * hb.Z;
                double signedDistance = Double3.Dot(centerDelta, axis);
                double overlap = radiusA + radiusB - Math.Abs(signedDistance);
                if (overlap <= 0d)
                {
                    separated = true;
                    return;
                }
                if (overlap < bestOverlap)
                {
                    bestOverlap = overlap;
                    bestAxis = signedDistance >= 0d ? axis : -axis;
                }
            }

            TestAxis(a0);
            TestAxis(a1);
            TestAxis(a2);
            TestAxis(b0);
            TestAxis(b1);
            TestAxis(b2);
            for (int i = 0; i < 3; i++)
            {
                Double3 ai = i == 0 ? a0 : (i == 1 ? a1 : a2);
                for (int j = 0; j < 3; j++)
                {
                    Double3 bj = j == 0 ? b0 : (j == 1 ? b1 : b2);
                    TestAxis(Double3.Cross(ai, bj));
                }
            }

            if (separated)
            {
                depth = 0d;
                normalOut = default;
                pointOnB = default;
                return false;
            }

            depth = bestOverlap;
            normalOut = bestAxis;
            pointOnB = ClosestPointOnBox(b, a.Center);
            return true;
        }

        private static Double3 ClosestPointOnBox(in WorldPrimitive box, Double3 point)
        {
            Double3 local = box.Rotation.Conjugate.Rotate(point - box.Center);
            Double3 clamped = ClampToBox(local, box.HalfExtents);
            return box.Center + box.Rotation.Rotate(clamped);
        }

        private static Double3 ClampToBox(Double3 point, Double3 halfExtents) =>
            new Double3(
                Clamp(point.X, -halfExtents.X, halfExtents.X),
                Clamp(point.Y, -halfExtents.Y, halfExtents.Y),
                Clamp(point.Z, -halfExtents.Z, halfExtents.Z));

        private static double BoxSdf(Double3 point, Double3 halfExtents)
        {
            double qx = Math.Abs(point.X) - halfExtents.X;
            double qy = Math.Abs(point.Y) - halfExtents.Y;
            double qz = Math.Abs(point.Z) - halfExtents.Z;
            double ox = qx > 0d ? qx : 0d;
            double oy = qy > 0d ? qy : 0d;
            double oz = qz > 0d ? qz : 0d;
            double outside = Math.Sqrt(ox * ox + oy * oy + oz * oz);
            double inside = Math.Min(Math.Max(qx, Math.Max(qy, qz)), 0d);
            return outside + inside;
        }

        private static Double3 ClosestPointOnSegment(Double3 point, Double3 a, Double3 b)
        {
            Double3 ab = b - a;
            double lengthSquared = ab.LengthSquared;
            if (lengthSquared <= Epsilon)
            {
                return a;
            }
            double t = Clamp(Double3.Dot(point - a, ab) / lengthSquared, 0d, 1d);
            return a + ab * t;
        }

        private static void ClosestPointsOnSegments(
            Double3 a0, Double3 a1, Double3 b0, Double3 b1, out Double3 pointA, out Double3 pointB)
        {
            Double3 d1 = a1 - a0;
            Double3 d2 = b1 - b0;
            Double3 r = a0 - b0;
            double a = d1.LengthSquared;
            double e = d2.LengthSquared;
            double f = Double3.Dot(d2, r);
            double s;
            double t;
            if (a <= Epsilon && e <= Epsilon)
            {
                s = 0d;
                t = 0d;
            }
            else if (a <= Epsilon)
            {
                s = 0d;
                t = Clamp(f / e, 0d, 1d);
            }
            else
            {
                double c = Double3.Dot(d1, r);
                if (e <= Epsilon)
                {
                    t = 0d;
                    s = Clamp(-c / a, 0d, 1d);
                }
                else
                {
                    double b = Double3.Dot(d1, d2);
                    double denominator = a * e - b * b;
                    s = Math.Abs(denominator) > Epsilon ? Clamp((b * f - c * e) / denominator, 0d, 1d) : 0d;
                    t = (b * s + f) / e;
                    if (t < 0d)
                    {
                        t = 0d;
                        s = Clamp(-c / a, 0d, 1d);
                    }
                    else if (t > 1d)
                    {
                        t = 1d;
                        s = Clamp((b - c) / a, 0d, 1d);
                    }
                }
            }
            pointA = a0 + d1 * s;
            pointB = b0 + d2 * t;
        }

        private static Double3 AnyPerpendicular(Double3 axis)
        {
            Double3 reference = Math.Abs(axis.X) <= Math.Abs(axis.Y) && Math.Abs(axis.X) <= Math.Abs(axis.Z)
                ? Double3.UnitX
                : (Math.Abs(axis.Y) <= Math.Abs(axis.Z) ? Double3.UnitY : Double3.UnitZ);
            Double3 perpendicular = Double3.Cross(axis, reference);
            double length = perpendicular.Length;
            return length > Epsilon ? perpendicular / length : Double3.UnitX;
        }

        private static double Clamp(double value, double min, double max) =>
            value < min ? min : (value > max ? max : value);
    }
}
