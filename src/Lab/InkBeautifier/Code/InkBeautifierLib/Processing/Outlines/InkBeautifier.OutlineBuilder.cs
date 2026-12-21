using InkBeautifierLib.Geometry;
using InkBeautifierLib.Models;

namespace InkBeautifierLib.Processing;

public sealed partial class InkBeautifier
{
    private const double MinimumWidthRatio = 0.2;
    private const double MinimumTemplateArcTurn = 0.05;
    private const double MinimumTemplateArcAlignment = -0.9;

    private bool TryAddPoint(StrokeState stroke, InkInputPoint input)
    {
        RawPoint last = stroke.RawPoints[^1];
        InkPoint2D position = input.Position;
        double distance = InkPoint2D.Distance(last.Position, position);
        long elapsed = input.Timestamp - last.Timestamp;
        bool isUp = input.Status == InkPointerStatus.Up;
        bool isShortStrokeUp = isUp && stroke.RawPoints.Count <= 2;

        if (!isUp && (elapsed < Options.MinimumTimeInterval || distance < double.Epsilon))
        {
            return false;
        }

        if (isUp && distance < double.Epsilon)
        {
            if (stroke.RawPoints.Count == 1)
            {
                stroke.IsTap = true;
                return true;
            }

            if (stroke.RawPoints.Count == 2)
            {
                return true;
            }

            return elapsed is > 0 and <= 20;
        }

        bool isTail = IsTail(stroke.NarrowPointCount, last.Position, position, isUp);
        if ((distance < Options.MinimumDistance || elapsed < Options.MinimumTimeInterval) &&
            !isShortStrokeUp &&
            !isTail)
        {
            return false;
        }

        if (elapsed <= 0)
        {
            return false;
        }

        double speed = distance / elapsed;
        if (isUp && !isShortStrokeUp && speed < 0.03)
        {
            return false;
        }

        double pressure = input.Pressure is > 0 and <= 1 ? input.Pressure : 0.5;
        double velocityWidth = Options.MaximumWidth * Math.Exp(-Options.VelocityResponse * speed);
        double pressureScale = 1 - Options.PressureInfluence + (Options.PressureInfluence * pressure * 2);
        double width = Math.Clamp
        (
            velocityWidth * pressureScale,
            Options.MaximumWidth * MinimumWidthRatio,
            Options.MaximumWidth
        );

        var point = new RawPoint(position, input.Timestamp, speed, speed, width / 2, width / 2);
        stroke.RawPoints.Add(point);

        if (isUp && stroke.RawPoints.Count > 2)
        {
            RawPoint previous = stroke.RawPoints[^2];
            double maximumHalfWidth = previous.HalfWidth * 1.3;
            if (point.HalfWidth > maximumHalfWidth)
            {
                point = point with { RawHalfWidth = maximumHalfWidth, HalfWidth = maximumHalfWidth };
                stroke.RawPoints[^1] = point;
            }
        }

        if (stroke.RawPoints.Count == 2)
        {
            RawPoint second = stroke.RawPoints[1];
            stroke.RawPoints[0] = stroke.RawPoints[0] with
            {
                RawSpeed = second.RawSpeed,
                SmoothSpeed = second.SmoothSpeed,
                RawHalfWidth = second.RawHalfWidth,
                HalfWidth = second.HalfWidth
            };
        }

        SmoothCurrentSpeed(stroke.RawPoints);

        if (!isTail)
        {
            SmoothCurrentWidth(stroke.RawPoints);
        }

        RawPoint current = stroke.RawPoints[^1];
        if (stroke.RawPoints.Count > 2)
        {
            if (current.HalfWidth / Options.MaximumWidth < 0.4)
            {
                stroke.NarrowPointCount++;
            }
            else
            {
                stroke.NarrowPointCount = 0;
            }
        }

        if (isTail && current.HalfWidth / Options.MaximumWidth < 0.4)
        {
            stroke.RawPoints[^1] = current with { HalfWidth = 0.03 };
        }

        return true;
    }

    private static void SmoothCurrentSpeed(List<RawPoint> points)
    {
        int count = points.Count;
        if (count == 2)
        {
            double speed = (0.6 * points[0].RawSpeed) + (0.4 * points[1].RawSpeed);
            points[1] = points[1] with { SmoothSpeed = speed };
        }
        else if (count == 3)
        {
            double speed = (0.3 * points[0].SmoothSpeed) + (0.3 * points[1].SmoothSpeed) +
                           (0.4 * points[2].RawSpeed);
            points[2] = points[2] with { SmoothSpeed = speed };
        }
        else if (count >= 4)
        {
            double speed = (0.1 * points[^4].SmoothSpeed) + (0.2 * points[^3].SmoothSpeed) +
                           (0.3 * points[^2].SmoothSpeed) + (0.4 * points[^1].RawSpeed);
            points[^1] = points[^1] with { SmoothSpeed = speed };
        }
    }

    private static void SmoothCurrentWidth(List<RawPoint> points)
    {
        int count = points.Count;
        if (count == 2)
        {
            double halfWidth = (0.6 * points[0].RawHalfWidth) + (0.4 * points[1].RawHalfWidth);
            points[0] = points[0] with { HalfWidth = halfWidth };
            points[1] = points[1] with { HalfWidth = halfWidth };
        }
        else if (count == 3)
        {
            double halfWidth = (0.3 * points[0].HalfWidth) + (0.3 * points[1].HalfWidth) +
                               (0.4 * points[2].RawHalfWidth);
            points[2] = points[2] with { HalfWidth = halfWidth };
        }
        else if (count >= 4)
        {
            double halfWidth = (0.1 * points[^4].HalfWidth) + (0.2 * points[^3].HalfWidth) +
                               (0.3 * points[^2].HalfWidth) + (0.4 * points[^1].RawHalfWidth);
            points[^1] = points[^1] with { HalfWidth = halfWidth };
        }
    }

    private static bool IsTail
    (
        int narrowPointCount,
        InkPoint2D previousPosition,
        InkPoint2D currentPosition,
        bool isUp
    )
    {
        if (!isUp)
        {
            return false;
        }

        double angle = Math.Atan2
        (
            currentPosition.Y - previousPosition.Y,
            currentPosition.X - previousPosition.X
        ) * 180 / Math.PI;
        bool isUpwardDirection = angle is > -155 and < -35;
        return narrowPointCount >= 3 || (isUpwardDirection && narrowPointCount >= 2);
    }

    private static void AppendStableSplineSamples(StrokeState stroke)
    {
        int count = stroke.RawPoints.Count;
        if (count == 2)
        {
            stroke.Samples.Add(stroke.RawPoints[0]);
        }
        else if (count >= 4)
        {
            // 相邻折返判定需要两个后续输入点，末尾四个跨段暂不固化。
            AppendSplineSegment(stroke, count - 6);
        }
    }

    private static RawPoint GetSplineControl(IReadOnlyList<RawPoint> points, int index)
    {
        RawPoint point = points[index];
        if (index == 0 || index == points.Count - 1) return point;

        // 均匀三次样条在结点的偏移为二阶差分的 1/6；只补偿大的切角。
        InkPoint2D p = point.Position;
        double dx = (2 * p.X - points[index - 1].Position.X - points[index + 1].Position.X) / 6;
        double dy = (2 * p.Y - points[index - 1].Position.Y - points[index + 1].Position.Y) / 6;
        // 接近原路折返时弦方向不稳定，保留完整偏差。
        InkPoint2D before = points[index - 1].Position;
        InkPoint2D after = points[index + 1].Position;
        InkPoint2D incoming = GetDirection(before, p);
        InkPoint2D outgoing = GetDirection(p, after);
        double alignment = Dot(incoming, outgoing);
        double left = point.DistanceFrom(points[index - 1]);
        double right = point.DistanceFrom(points[index + 1]);
        if (alignment > MinimumTemplateArcAlignment)
        {
            InkPoint2D chord = GetDirection(before, after);
            double along = dx * chord.X + dy * chord.Y;
            dx -= along * chord.X;
            dy -= along * chord.Y;
        }
        double deviation = Math.Sqrt(dx * dx + dy * dy);
        const double tolerance = 6;
        double scale = deviation > tolerance ? 1.5 * (1 - tolerance / deviation) : 0;
        InkPoint2D control = new(p.X + scale * dx, p.Y + scale * dy);
        double shorter = Math.Min(left, right);
        double longer = Math.Max(left, right);
        double turn = Cross(incoming, outgoing);
        if (alignment <= 0.5 || shorter <= 0.01 || longer <= 2 * shorter || Math.Abs(turn) <= 1e-6)
        {
            return point with { Position = control };
        }

        // 相邻的急折不能被长弦拖走；间距比从 2 到 4 时逐渐启用重分布。
        double confidence = Math.Clamp(4 * (alignment - 0.5), 0, 1);
        if (index >= 2)
        {
            confidence = Math.Min(confidence, 2 * Dot(GetDirection(points[index - 2].Position, before), incoming));
        }
        if (index + 2 < points.Count)
        {
            confidence = Math.Min(confidence, 2 * Dot(outgoing, GetDirection(after, points[index + 2].Position)));
        }
        double weight = Math.Clamp(confidence, 0, 1) * Math.Min(1, longer / (2 * shorter) - 1);
        InkPoint2D arc = RedistributeArcControl(p, incoming, left, right, turn, alignment);
        return point with { Position = new InkPoint2D(control.X + weight * (arc.X - control.X),
            control.Y + weight * (arc.Y - control.Y)) };
    }

    private static InkPoint2D RedistributeArcControl(InkPoint2D point, InkPoint2D incoming, double left,
        double right, double turn, double alignment)
    {
        // 三点外接圆的两段半圆心角之和为转角。沿圆弧移动弧长差的四分之一，
        // 使交替长短弦趋向等距，又不把控制点拉到弦内。
        double leftAngle = Math.Atan2(left * turn, right + left * alignment);
        double rightAngle = Math.Atan2(right * turn, left + right * alignment);
        // 小弦可能靠近真实折角，位移不超过其弧长，避免被远端采样拖走。
        double limit = Math.Min(Math.Abs(leftAngle), Math.Abs(rightAngle));
        double halfShift = Math.Clamp((rightAngle - leftAngle) / 4, -limit, limit);
        double shift = left * Math.Sin(halfShift) / Math.Sin(leftAngle);
        double direction = Math.Atan2(incoming.Y, incoming.X) + leftAngle + halfShift;
        return new InkPoint2D(point.X + shift * Math.Cos(direction), point.Y + shift * Math.Sin(direction));
    }

    private static double SecondDifference(RawPoint a, RawPoint b, RawPoint c)
    {
        double x = a.Position.X - 2 * b.Position.X + c.Position.X;
        double y = a.Position.Y - 2 * b.Position.Y + c.Position.Y;
        return Math.Sqrt(x * x + y * y);
    }

    private static void AppendSplineSegment(StrokeState stroke, int index)
    {
        var points = stroke.RawPoints;
        int last = points.Count - 1;
        RawPoint p0 = GetSplineControl(points, Math.Clamp(index, 0, last));
        RawPoint p1 = GetSplineControl(points, Math.Clamp(index + 1, 0, last));
        RawPoint p2 = GetSplineControl(points, Math.Clamp(index + 2, 0, last));
        RawPoint p3 = GetSplineControl(points, Math.Clamp(index + 3, 0, last));
        double spanLength = (p0.DistanceFrom(p1) + 4 * p1.DistanceFrom(p2) + p2.DistanceFrom(p3)) / 6;
        // 重复端点的首尾跨段在位置与宽度上均沿直线变化，两个端点即可扫掠。
        double curvature = Math.Max(SecondDifference(p0, p1, p2), SecondDifference(p1, p2, p3));
        // 线段近似误差不超过 max|C''| / (8 * steps²)，目标为 0.25 DIP。
        int steps = 1;
        if (index != -2 && index != last - 1)
        {
            steps = 4;
            while (steps < 32 && (spanLength > steps * 8 || curvature > 2 * steps * steps))
            {
                steps *= 2;
            }
        }
        for (int i = 1; i <= steps; i++)
        {
            double t = (double)i / steps;
            double u = 1 - t;
            double t2 = t * t;
            double t3 = t2 * t;
            double a = u * u * u / 6;
            double b = (4 - 6 * t2 + 3 * t3) / 6;
            double c = (1 + 3 * t + 3 * t2 - 3 * t3) / 6;
            double d = t3 / 6;
            double width = a * p0.HalfWidth + b * p1.HalfWidth + c * p2.HalfWidth + d * p3.HalfWidth;
            var position = new InkPoint2D(
                a * p0.Position.X + b * p1.Position.X + c * p2.Position.X + d * p3.Position.X,
                a * p0.Position.Y + b * p1.Position.Y + c * p2.Position.Y + d * p3.Position.Y);
            RawPoint sample = p2 with { Position = position, HalfWidth = width, RawHalfWidth = width };
            if (index == last - 1 && i == steps)
            {
                stroke.Samples.Add(points[last]);
            }
            else if (sample.DistanceFrom(stroke.Samples[^1]) > 0.01)
            {
                stroke.Samples.Add(sample);
            }
        }
    }

    private StrokeGeometry BuildGeometry(StrokeState stroke)
    {
        if (stroke.IsTap || stroke.RawPoints.Count == 1)
        {
            IReadOnlyList<InkPoint2D> tap = PlacePenCap(stroke.RawPoints[0].Position, Options.MaximumWidth * 0.4);
            return new StrokeGeometry(tap, [tap]);
        }

        var samples = stroke.Samples;
        int stableSampleCount = samples.Count;
        int count = stroke.RawPoints.Count;
        try
        {
            if (count >= 3)
            {
                AppendSplineSegment(stroke, count - 5);
            }
            AppendSplineSegment(stroke, count - 4);
            AppendSplineSegment(stroke, count - 3);
            AppendSplineSegment(stroke, count - 2);
            if (count == 2)
            {
                // 两点样条等宽且共线，相邻扫掠单元可合并为一个凸轮廓。
                IReadOnlyList<InkPoint2D> shortStroke = BuildSweepCell(samples[0], samples[^1]);
                return new StrokeGeometry(shortStroke, [shortStroke]);
            }

            PrepareSampleCache(stroke, samples);
            IReadOnlyList<InkPoint2D> templateSweep = BuildTemplateSweepOutline(samples, stroke);
            IReadOnlyList<InkPoint2D> outline = templateSweep.Count >= 3 && templateSweep.All
            (static point =>
                double.IsFinite(point.X) && double.IsFinite(point.Y)
            )
                ? templateSweep
                : BuildNormalOffsetOutline(samples);
            var outlines = BuildSweepCells(samples, stroke);
            outline = RepairSampleCoverage(outline, samples, stroke.PointOverlaps);
            return new StrokeGeometry(outline, outlines.AsReadOnly());
        }
        finally
        {
            // 临时末段只用于本帧；保留与稳定样本对应的增量缓存。
            samples.RemoveRange(stableSampleCount, samples.Count - stableSampleCount);
            TrimPreview(stroke.CachedSamples, stableSampleCount);
            TrimPreview(stroke.PointOverlaps, stableSampleCount);
            TrimPreview(stroke.SegmentOverlaps, stableSampleCount - 1);
            TrimPreview(stroke.SweepCells, stableSampleCount - 1);
        }
    }

    private static void TrimPreview<T>(List<T> cache, int stableCount)
    {
        if (cache.Count > stableCount)
        {
            cache.RemoveRange(stableCount, cache.Count - stableCount);
        }
    }

    private static List<IReadOnlyList<InkPoint2D>> BuildSweepCells
    (
        IReadOnlyList<RawPoint> samples,
        StrokeState stroke
    )
    {
        var outlines = new List<IReadOnlyList<InkPoint2D>>(samples.Count - 1);
        for (int index = 0; index < samples.Count - 1; index++)
        {
            if (index == stroke.SweepCells.Count)
            {
                stroke.SweepCells.Add(BuildSweepCell(samples[index], samples[index + 1]));
            }

            outlines.Add(stroke.SweepCells[index]);
        }

        return outlines;
    }

    private static IReadOnlyList<InkPoint2D> BuildSweepCell(RawPoint from, RawPoint to)
    {
        var candidates = new List<InkPoint2D>(PenCapTemplate.Length * 2);
        AddPenCap(candidates, from.Position, from.HalfWidth);
        AddPenCap(candidates, to.Position, to.HalfWidth);
        InkPoint2D[] cell = BuildConvexHull(candidates).ToArray();
        if (GetSignedArea(cell) < 0) Array.Reverse(cell);
        return Array.AsReadOnly(cell);
    }

    private static void PrepareSampleCache(StrokeState stroke, IReadOnlyList<RawPoint> samples)
    {
        // 已缓存的样本都是不会被后续输入改写的前缀。
        for (int i = stroke.CachedSamples.Count; i < samples.Count; i++)
        {
            stroke.CachedSamples.Add(samples[i]);
            stroke.PointOverlaps.Add(i >= 2 && OverlapsEarlierSweepAtPoint(samples, i));
        }
    }

    private static IReadOnlyList<InkPoint2D> BuildTemplateSweepOutline(IReadOnlyList<RawPoint> samples, StrokeState stroke)
    {
        var forwardBoundary = new List<InkPoint2D>((samples.Count * 4) + PenCapTemplate.Length);
        var reverseBoundary = new List<InkPoint2D>((samples.Count * 4) + PenCapTemplate.Length);

        InkPoint2D initialTangent = GetDirection(samples[0].Position, samples[1].Position);
        InkPoint2D previousTangent = initialTangent;
        (int initialForwardIndex, int initialReverseIndex) = GetTemplateSupportIndices(previousTangent);
        int previousForwardIndex = initialForwardIndex;
        int previousReverseIndex = initialReverseIndex;
        AppendBoundaryPoint(forwardBoundary, PlaceTemplatePoint(samples[0], PenCapTemplate[previousForwardIndex]));
        AppendBoundaryPoint(reverseBoundary, PlaceTemplatePoint(samples[0], PenCapTemplate[previousReverseIndex]));

        for (int index = 0; index < samples.Count - 1; index++)
        {
            RawPoint sample = samples[index];
            RawPoint nextSample = samples[index + 1];
            InkPoint2D tangent = index == 0
                ? previousTangent
                : GetDirection(sample.Position, nextSample.Position);
            (int forwardIndex, int reverseIndex) = GetTemplateSupportIndices(tangent);
            if (index == stroke.SegmentOverlaps.Count)
            {
                stroke.SegmentOverlaps.Add(index > 0 && OverlapsEarlierSweep(samples, index));
            }
            bool overlapsEarlierSweep = stroke.SegmentOverlaps[index];

            double turn = index > 0 ? Cross(previousTangent, tangent) : 0;
            if (index > 0 && !overlapsEarlierSweep)
            {
                double alignment = Dot(previousTangent, tangent);
                if (alignment > MinimumTemplateArcAlignment && turn < -MinimumTemplateArcTurn)
                {
                    AddBoundaryTemplateArc
                    (
                        forwardBoundary,
                        sample,
                        previousForwardIndex,
                        forwardIndex,
                        new InkPoint2D(-tangent.Y, tangent.X)
                    );
                }
                else if (alignment > MinimumTemplateArcAlignment && turn > MinimumTemplateArcTurn)
                {
                    AddBoundaryTemplateArc
                    (
                        reverseBoundary,
                        sample,
                        previousReverseIndex,
                        reverseIndex,
                        new InkPoint2D(tangent.Y, -tangent.X)
                    );
                }
            }

            InkPoint2D forwardPoint = PlaceTemplatePoint(nextSample, PenCapTemplate[forwardIndex]);
            InkPoint2D reversePoint = PlaceTemplatePoint(nextSample, PenCapTemplate[reverseIndex]);
            if (overlapsEarlierSweep)
            {
                if (turn < -MinimumTemplateArcTurn)
                {
                    TrimOuterBoundaryAtEarlierIntersection(forwardBoundary, forwardPoint, sample.HalfWidth);
                }
                else if (turn > MinimumTemplateArcTurn)
                {
                    TrimOuterBoundaryAtEarlierIntersection(reverseBoundary, reversePoint, sample.HalfWidth);
                }
            }

            AppendBoundaryPair
            (
                forwardBoundary,
                reverseBoundary,
                forwardPoint,
                reversePoint,
                sample.HalfWidth
            );
            previousForwardIndex = forwardIndex;
            previousReverseIndex = reverseIndex;
            previousTangent = tangent;
        }

        RawPoint last = samples[^1];
        if (!stroke.PointOverlaps[samples.Count - 1])
        {
            AddTemplateArc
            (
                forwardBoundary,
                last,
                previousForwardIndex,
                previousReverseIndex,
                previousTangent
            );
        }

        AppendBoundarySeam(forwardBoundary, reverseBoundary, true);

        RawPoint first = samples[0];
        bool leftStart = false;
        foreach (RawPoint sample in samples)
        {
            double distance = first.DistanceFrom(sample);
            if (distance > first.HalfWidth + sample.HalfWidth)
            {
                leftStart = true;
            }
            else if (leftStart)
            {
                return RemoveConsecutiveDuplicates(forwardBoundary);
            }
        }
        AddTemplateArc
        (
            forwardBoundary,
            first,
            initialReverseIndex,
            initialForwardIndex,
            Negate(initialTangent)
        );
        return RemoveConsecutiveDuplicates(forwardBoundary);
    }

    private static bool OverlapsEarlierSweepAtPoint(IReadOnlyList<RawPoint> samples, int currentIndex)
    {
        RawPoint current = samples[currentIndex];
        InkPoint2D currentPosition = current.Position;
        int lastIndex = currentIndex - 2;
        RawPoint earlier = samples[0];
        for (int index = 0; index <= lastIndex; index++)
        {
            double pointOverlapDistance = current.HalfWidth + earlier.HalfWidth;
            InkPoint2D earlierPosition = earlier.Position;
            if (GetDistanceSquared(currentPosition, earlierPosition) <= pointOverlapDistance * pointOverlapDistance)
            {
                return true;
            }

            if (index < lastIndex)
            {
                RawPoint nextEarlier = samples[index + 1];
                double overlapDistance = current.HalfWidth + Math.Max(earlier.HalfWidth, nextEarlier.HalfWidth);
                double overlapDistanceSquared = overlapDistance * overlapDistance;
                InkPoint2D nextEarlierPosition = nextEarlier.Position;
                double earlierSegmentMinX = Math.Min(earlierPosition.X, nextEarlierPosition.X);
                double earlierSegmentMaxX = Math.Max(earlierPosition.X, nextEarlierPosition.X);
                double earlierSegmentMinY = Math.Min(earlierPosition.Y, nextEarlierPosition.Y);
                double earlierSegmentMaxY = Math.Max(earlierPosition.Y, nextEarlierPosition.Y);
                if (AreBoundsWithinDistanceSquared
                    (
                        currentPosition.X,
                        currentPosition.X,
                        currentPosition.Y,
                        currentPosition.Y,
                        earlierSegmentMinX,
                        earlierSegmentMaxX,
                        earlierSegmentMinY,
                        earlierSegmentMaxY,
                        overlapDistanceSquared
                    ))
                {
                    double earlierSegmentX = nextEarlierPosition.X - earlierPosition.X;
                    double earlierSegmentY = nextEarlierPosition.Y - earlierPosition.Y;
                    double earlierSegmentLengthSquared =
                        (earlierSegmentX * earlierSegmentX) + (earlierSegmentY * earlierSegmentY);
                    if (GetDistanceToSegmentSquared
                        (
                            currentPosition,
                            earlierPosition,
                            earlierSegmentX,
                            earlierSegmentY,
                            earlierSegmentLengthSquared
                        ) <=
                        overlapDistanceSquared)
                    {
                        return true;
                    }
                }

                earlier = nextEarlier;
            }
        }

        return false;
    }

    private static bool OverlapsEarlierSweep(IReadOnlyList<RawPoint> samples, int currentIndex)
    {
        RawPoint current = samples[currentIndex];
        RawPoint next = samples[currentIndex + 1];
        InkPoint2D currentPosition = current.Position;
        InkPoint2D nextPosition = next.Position;
        double currentHalfWidth = Math.Max(current.HalfWidth, next.HalfWidth);
        double currentSegmentX = nextPosition.X - currentPosition.X;
        double currentSegmentY = nextPosition.Y - currentPosition.Y;
        double currentSegmentLengthSquared =
            (currentSegmentX * currentSegmentX) + (currentSegmentY * currentSegmentY);
        double currentSegmentMinX = Math.Min(currentPosition.X, nextPosition.X);
        double currentSegmentMaxX = Math.Max(currentPosition.X, nextPosition.X);
        double currentSegmentMinY = Math.Min(currentPosition.Y, nextPosition.Y);
        double currentSegmentMaxY = Math.Max(currentPosition.Y, nextPosition.Y);
        int lastIndex = currentIndex - 2;
        RawPoint earlier = samples[0];
        for (int index = 0; index <= lastIndex; index++)
        {
            double pointOverlapDistance = currentHalfWidth + earlier.HalfWidth;
            double pointOverlapDistanceSquared = pointOverlapDistance * pointOverlapDistance;
            InkPoint2D earlierPosition = earlier.Position;
            if (GetDistanceSquared(currentPosition, earlierPosition) <= pointOverlapDistanceSquared ||
                (AreBoundsWithinDistanceSquared
                 (
                     earlierPosition.X,
                     earlierPosition.X,
                     earlierPosition.Y,
                     earlierPosition.Y,
                     currentSegmentMinX,
                     currentSegmentMaxX,
                     currentSegmentMinY,
                     currentSegmentMaxY,
                     pointOverlapDistanceSquared
                 ) &&
                 GetDistanceToSegmentSquared
                 (
                     earlierPosition,
                     currentPosition,
                     currentSegmentX,
                     currentSegmentY,
                     currentSegmentLengthSquared
                 ) <=
                 pointOverlapDistanceSquared))
            {
                return true;
            }

            if (index < lastIndex)
            {
                RawPoint nextEarlier = samples[index + 1];
                double earlierHalfWidth = Math.Max(earlier.HalfWidth, nextEarlier.HalfWidth);
                double pointToEarlierSweepDistance = current.HalfWidth + earlierHalfWidth;
                double pointToEarlierSweepDistanceSquared = pointToEarlierSweepDistance * pointToEarlierSweepDistance;
                double overlapDistance = currentHalfWidth + earlierHalfWidth;
                double overlapDistanceSquared = overlapDistance * overlapDistance;
                InkPoint2D nextEarlierPosition = nextEarlier.Position;
                double earlierSegmentMinX = Math.Min(earlierPosition.X, nextEarlierPosition.X);
                double earlierSegmentMaxX = Math.Max(earlierPosition.X, nextEarlierPosition.X);
                double earlierSegmentMinY = Math.Min(earlierPosition.Y, nextEarlierPosition.Y);
                double earlierSegmentMaxY = Math.Max(earlierPosition.Y, nextEarlierPosition.Y);
                double earlierSegmentX = 0;
                double earlierSegmentY = 0;
                double earlierSegmentLengthSquared = 0;
                bool hasEarlierSegmentParameters = false;
                if (AreBoundsWithinDistanceSquared
                    (
                        currentPosition.X,
                        currentPosition.X,
                        currentPosition.Y,
                        currentPosition.Y,
                        earlierSegmentMinX,
                        earlierSegmentMaxX,
                        earlierSegmentMinY,
                        earlierSegmentMaxY,
                        pointToEarlierSweepDistanceSquared
                    ))
                {
                    earlierSegmentX = nextEarlierPosition.X - earlierPosition.X;
                    earlierSegmentY = nextEarlierPosition.Y - earlierPosition.Y;
                    earlierSegmentLengthSquared =
                        (earlierSegmentX * earlierSegmentX) + (earlierSegmentY * earlierSegmentY);
                    hasEarlierSegmentParameters = true;
                    if (GetDistanceToSegmentSquared
                        (
                            currentPosition,
                            earlierPosition,
                            earlierSegmentX,
                            earlierSegmentY,
                            earlierSegmentLengthSquared
                        ) <=
                        pointToEarlierSweepDistanceSquared)
                    {
                        return true;
                    }
                }

                if (AreBoundsWithinDistanceSquared
                    (
                        currentSegmentMinX,
                        currentSegmentMaxX,
                        currentSegmentMinY,
                        currentSegmentMaxY,
                        earlierSegmentMinX,
                        earlierSegmentMaxX,
                        earlierSegmentMinY,
                        earlierSegmentMaxY,
                        overlapDistanceSquared
                    ))
                {
                    if (!hasEarlierSegmentParameters)
                    {
                        earlierSegmentX = nextEarlierPosition.X - earlierPosition.X;
                        earlierSegmentY = nextEarlierPosition.Y - earlierPosition.Y;
                        earlierSegmentLengthSquared =
                            (earlierSegmentX * earlierSegmentX) + (earlierSegmentY * earlierSegmentY);
                    }

                    if (AreSegmentsWithinDistanceSquared
                        (
                            currentPosition,
                            nextPosition,
                            currentSegmentMinX,
                            currentSegmentMaxX,
                            currentSegmentMinY,
                            currentSegmentMaxY,
                            currentSegmentX,
                            currentSegmentY,
                            currentSegmentLengthSquared,
                            earlierPosition,
                            nextEarlierPosition,
                            earlierSegmentMinX,
                            earlierSegmentMaxX,
                            earlierSegmentMinY,
                            earlierSegmentMaxY,
                            earlierSegmentX,
                            earlierSegmentY,
                            earlierSegmentLengthSquared,
                            overlapDistanceSquared
                        ))
                    {
                        return true;
                    }
                }

                earlier = nextEarlier;
            }
        }

        return false;
    }

    private static bool AreBoundsWithinDistanceSquared
    (
        double firstMinX,
        double firstMaxX,
        double firstMinY,
        double firstMaxY,
        double secondMinX,
        double secondMaxX,
        double secondMinY,
        double secondMaxY,
        double distanceSquared
    )
    {
        double horizontalGap = Math.Max
        (
            0,
            Math.Max(firstMinX - secondMaxX, secondMinX - firstMaxX)
        );
        double verticalGap = Math.Max
        (
            0,
            Math.Max(firstMinY - secondMaxY, secondMinY - firstMaxY)
        );
        return (horizontalGap * horizontalGap) + (verticalGap * verticalGap) <= distanceSquared;
    }

    private static bool AreSegmentsWithinDistanceSquared
    (
        InkPoint2D firstStart,
        InkPoint2D firstEnd,
        double firstMinX,
        double firstMaxX,
        double firstMinY,
        double firstMaxY,
        double firstDx,
        double firstDy,
        double firstLengthSquared,
        InkPoint2D secondStart,
        InkPoint2D secondEnd,
        double secondMinX,
        double secondMaxX,
        double secondMinY,
        double secondMaxY,
        double secondDx,
        double secondDy,
        double secondLengthSquared,
        double distanceSquared
    )
    {
        if (TryGetSegmentIntersection
            (
                firstStart,
                firstMinX,
                firstMaxX,
                firstMinY,
                firstMaxY,
                firstDx,
                firstDy,
                secondStart,
                secondMinX,
                secondMaxX,
                secondMinY,
                secondMaxY,
                secondDx,
                secondDy,
                out _
            ))
        {
            return true;
        }

        if (GetDistanceToSegmentSquared(firstStart, secondStart, secondDx, secondDy, secondLengthSquared) <=
            distanceSquared ||
            GetDistanceToSegmentSquared(firstEnd, secondStart, secondDx, secondDy, secondLengthSquared) <=
            distanceSquared)
        {
            return true;
        }

        return GetDistanceToSegmentSquared(secondStart, firstStart, firstDx, firstDy, firstLengthSquared) <=
               distanceSquared ||
               GetDistanceToSegmentSquared(secondEnd, firstStart, firstDx, firstDy, firstLengthSquared) <=
               distanceSquared;
    }

    private static double GetDistanceToSegmentSquared(InkPoint2D point, InkPoint2D start, InkPoint2D end)
    {
        double dx = end.X - start.X;
        double dy = end.Y - start.Y;
        double lengthSquared = (dx * dx) + (dy * dy);
        return GetDistanceToSegmentSquared(point, start, dx, dy, lengthSquared);
    }

    private static double GetDistanceToSegmentSquared
    (
        InkPoint2D point,
        InkPoint2D start,
        double dx,
        double dy,
        double lengthSquared
    )
    {
        if (lengthSquared <= 1e-12)
        {
            return GetDistanceSquared(point, start);
        }

        double amount = Math.Clamp
        (
            (((point.X - start.X) * dx) + ((point.Y - start.Y) * dy)) / lengthSquared,
            0,
            1
        );
        double projectionX = start.X + (amount * dx);
        double projectionY = start.Y + (amount * dy);
        double distanceX = point.X - projectionX;
        double distanceY = point.Y - projectionY;
        return (distanceX * distanceX) + (distanceY * distanceY);
    }

    private static double GetDistanceSquared(InkPoint2D left, InkPoint2D right)
    {
        double x = left.X - right.X;
        double y = left.Y - right.Y;
        return (x * x) + (y * y);
    }

    private static (int ForwardIndex, int ReverseIndex) GetTemplateSupportIndices(InkPoint2D tangent)
    {
        double normalX = -tangent.Y;
        double normalY = tangent.X;
        int forwardIndex = 0;
        int reverseIndex = 0;
        double maximumProjection = double.NegativeInfinity;
        double minimumProjection = double.PositiveInfinity;

        for (int index = 0; index < PenCapTemplate.Length; index++)
        {
            InkPoint2D templatePoint = PenCapTemplate[index];
            double projection = (templatePoint.X * normalX) + (templatePoint.Y * normalY);
            if (projection > maximumProjection)
            {
                maximumProjection = projection;
                forwardIndex = index;
            }

            if (projection < minimumProjection)
            {
                minimumProjection = projection;
                reverseIndex = index;
            }
        }

        return (forwardIndex, reverseIndex);
    }

    private static void AddBoundaryTemplateArc
    (
        List<InkPoint2D> boundary,
        RawPoint sample,
        int startIndex,
        int endIndex,
        InkPoint2D preferredDirection
    )
    {
        if (startIndex == endIndex)
        {
            return;
        }

        int step = GetMaximumDirectionProjection(sample, startIndex, endIndex, 1, preferredDirection) >=
                   GetMaximumDirectionProjection(sample, startIndex, endIndex, -1, preferredDirection)
            ? 1
            : -1;
        int index = (startIndex + step + PenCapTemplate.Length) % PenCapTemplate.Length;
        while (true)
        {
            AppendBoundaryPoint(boundary, PlaceTemplatePoint(sample, PenCapTemplate[index]));
            if (index == endIndex)
            {
                return;
            }

            index = (index + step + PenCapTemplate.Length) % PenCapTemplate.Length;
        }
    }

    private static void AppendBoundarySeam
    (
        List<InkPoint2D> outline,
        IReadOnlyList<InkPoint2D> boundary,
        bool reverse
    )
    {
        int boundaryCount = boundary.Count;
        int index = reverse ? boundaryCount - 1 : 0;
        int endIndex = reverse ? -1 : boundaryCount;
        int step = reverse ? -1 : 1;
        int seamPointCount = Math.Min(PenCapTemplate.Length, boundaryCount);
        int appendedCount = 0;

        for (; index != endIndex; index += step)
        {
            if (appendedCount < seamPointCount)
            {
                AppendBoundaryPoint(outline, boundary[index]);
            }
            else
            {
                InkPoint2D point = boundary[index];
                if (GetDistanceSquared(outline[^1], point) > 1e-12)
                {
                    outline.Add(point);
                }
            }

            appendedCount++;
        }
    }

    private static void AppendBoundaryPair
    (
        List<InkPoint2D> forwardBoundary,
        List<InkPoint2D> reverseBoundary,
        InkPoint2D forwardPoint,
        InkPoint2D reversePoint,
        double halfWidth
    )
    {
        int reverseIntersectionIndex = -1;
        InkPoint2D forwardIntersection = default;
        int forwardIntersectionIndex = -1;
        InkPoint2D reverseIntersection = default;
        InkPoint2D forwardBoundaryEnd = default;
        InkPoint2D reverseBoundaryEnd = default;
        bool forwardIntersects = forwardBoundary.Count > 1 && reverseBoundary.Count > 1 &&
                                 TryFindCrossBoundaryIntersection
                                 (
                                     reverseBoundary,
                                     forwardBoundaryEnd = forwardBoundary[^1],
                                     forwardPoint,
                                     halfWidth,
                                     out reverseIntersectionIndex,
                                     out forwardIntersection
                                 );
        bool reverseIntersects = forwardBoundary.Count > 1 && reverseBoundary.Count > 1 &&
                                 TryFindCrossBoundaryIntersection
                                 (
                                     forwardBoundary,
                                     reverseBoundaryEnd = reverseBoundary[^1],
                                     reversePoint,
                                     halfWidth,
                                     out forwardIntersectionIndex,
                                     out reverseIntersection
                                 );

        if (forwardIntersects &&
            (!reverseIntersects ||
             GetDistanceSquared(forwardBoundaryEnd, forwardIntersection) <=
             GetDistanceSquared(reverseBoundaryEnd, reverseIntersection)))
        {
            reverseBoundary.RemoveRange
                (reverseIntersectionIndex + 1, reverseBoundary.Count - reverseIntersectionIndex - 1);
            AppendBoundaryPoint(reverseBoundary, forwardIntersection);
            AppendBoundaryPoint(forwardBoundary, forwardIntersection);
        }
        else if (reverseIntersects)
        {
            forwardBoundary.RemoveRange
                (forwardIntersectionIndex + 1, forwardBoundary.Count - forwardIntersectionIndex - 1);
            AppendBoundaryPoint(forwardBoundary, reverseIntersection);
            AppendBoundaryPoint(reverseBoundary, reverseIntersection);
        }

        AppendBoundaryPoint(forwardBoundary, forwardPoint);
        AppendBoundaryPoint(reverseBoundary, reversePoint);
    }

    private static int GetLocalBoundaryStart(IReadOnlyList<InkPoint2D> boundary, double halfWidth)
    {
        // 以笔尖绕行四周的弧长划分近邻，不随样条的细分次数变化。
        double remaining = 4 * Math.Tau * halfWidth;
        int i = boundary.Count - 1;
        while (i > 0 && remaining > 0)
        {
            remaining -= InkPoint2D.Distance(boundary[i], boundary[i - 1]);
            i--;
        }
        return i;
    }

    private static void TrimOuterBoundaryAtEarlierIntersection
    (
        List<InkPoint2D> boundary,
        InkPoint2D nextPoint,
        double halfWidth
    )
    {
        int boundaryCount = boundary.Count;
        int lastIndex = GetLocalBoundaryStart(boundary, halfWidth) - 1;
        if (lastIndex < 0)
        {
            return;
        }

        InkPoint2D segmentStart = boundary[boundaryCount - 1];
        double segmentMinX = Math.Min(segmentStart.X, nextPoint.X);
        double segmentMaxX = Math.Max(segmentStart.X, nextPoint.X);
        double segmentMinY = Math.Min(segmentStart.Y, nextPoint.Y);
        double segmentMaxY = Math.Max(segmentStart.Y, nextPoint.Y);
        double segmentX = nextPoint.X - segmentStart.X;
        double segmentY = nextPoint.Y - segmentStart.Y;
        int intersectionIndex = -1;
        InkPoint2D nearestIntersection = default;
        double nearestDistanceSquared = double.PositiveInfinity;
        InkPoint2D historicalEnd = boundary[lastIndex + 1];
        for (int index = lastIndex; index >= 0; index--)
        {
            InkPoint2D historicalStart = boundary[index];
            if (!TryGetSegmentIntersection
                (
                    historicalStart,
                    historicalEnd,
                    segmentStart,
                    nextPoint,
                    segmentMinX,
                    segmentMaxX,
                    segmentMinY,
                    segmentMaxY,
                    segmentX,
                    segmentY,
                    out InkPoint2D intersection
                ))
            {
                historicalEnd = historicalStart;
                continue;
            }

            historicalEnd = historicalStart;
            double distanceSquared = GetDistanceSquared(segmentStart, intersection);
            if (distanceSquared < nearestDistanceSquared)
            {
                intersectionIndex = index;
                nearestIntersection = intersection;
                nearestDistanceSquared = distanceSquared;
            }
        }

        if (intersectionIndex < 0)
        {
            return;
        }

        boundary.RemoveRange(intersectionIndex + 1, boundaryCount - intersectionIndex - 1);
        AppendBoundaryPoint(boundary, nearestIntersection);
    }

    private static bool TryFindCrossBoundaryIntersection
    (
        IReadOnlyList<InkPoint2D> boundary,
        InkPoint2D segmentStart,
        InkPoint2D segmentEnd,
        double halfWidth,
        out int intersectionIndex,
        out InkPoint2D intersection
    )
    {
        int boundaryCount = boundary.Count;
        int firstIndex = GetLocalBoundaryStart(boundary, halfWidth);
        intersectionIndex = -1;
        intersection = default;
        double nearestDistanceSquared = double.PositiveInfinity;
        double segmentMinX = Math.Min(segmentStart.X, segmentEnd.X);
        double segmentMaxX = Math.Max(segmentStart.X, segmentEnd.X);
        double segmentMinY = Math.Min(segmentStart.Y, segmentEnd.Y);
        double segmentMaxY = Math.Max(segmentStart.Y, segmentEnd.Y);
        double segmentX = segmentEnd.X - segmentStart.X;
        double segmentY = segmentEnd.Y - segmentStart.Y;
        InkPoint2D historicalEnd = boundary[boundaryCount - 1];
        for (int index = boundaryCount - 2; index >= firstIndex; index--)
        {
            InkPoint2D historicalStart = boundary[index];
            if (!TryGetSegmentIntersection
                (
                    historicalStart,
                    historicalEnd,
                    segmentStart,
                    segmentEnd,
                    segmentMinX,
                    segmentMaxX,
                    segmentMinY,
                    segmentMaxY,
                    segmentX,
                    segmentY,
                    out InkPoint2D candidate
                ))
            {
                historicalEnd = historicalStart;
                continue;
            }

            historicalEnd = historicalStart;
            double distanceSquared = GetDistanceSquared(segmentStart, candidate);
            if (distanceSquared < nearestDistanceSquared)
            {
                intersectionIndex = index;
                intersection = candidate;
                nearestDistanceSquared = distanceSquared;
            }
        }

        return intersectionIndex >= 0;
    }

    private static void AppendBoundaryPoint(List<InkPoint2D> boundary, InkPoint2D point)
    {
        int boundaryCount = boundary.Count;
        if (boundaryCount == 0)
        {
            boundary.Add(point);
            return;
        }

        InkPoint2D segmentStart = boundary[^1];
        if (GetDistanceSquared(segmentStart, point) <= 1e-12)
        {
            return;
        }

        double segmentMinX = Math.Min(segmentStart.X, point.X);
        double segmentMaxX = Math.Max(segmentStart.X, point.X);
        double segmentMinY = Math.Min(segmentStart.Y, point.Y);
        double segmentMaxY = Math.Max(segmentStart.Y, point.Y);
        double segmentX = point.X - segmentStart.X;
        double segmentY = point.Y - segmentStart.Y;
        int firstIndex = Math.Max(0, boundaryCount - PenCapTemplate.Length - 1);
        int intersectionIndex = -1;
        InkPoint2D nearestIntersection = default;
        double nearestDistanceSquared = double.PositiveInfinity;
        InkPoint2D historicalEnd = boundaryCount >= 3 ? boundary[^2] : default;
        for (int index = boundaryCount - 3; index >= firstIndex; index--)
        {
            InkPoint2D historicalStart = boundary[index];
            if (!TryGetSegmentIntersection
                (
                    historicalStart,
                    historicalEnd,
                    segmentStart,
                    point,
                    segmentMinX,
                    segmentMaxX,
                    segmentMinY,
                    segmentMaxY,
                    segmentX,
                    segmentY,
                    out InkPoint2D intersection
                ))
            {
                historicalEnd = historicalStart;
                continue;
            }

            historicalEnd = historicalStart;
            double distanceSquared = GetDistanceSquared(segmentStart, intersection);
            if (distanceSquared < nearestDistanceSquared)
            {
                intersectionIndex = index;
                nearestIntersection = intersection;
                nearestDistanceSquared = distanceSquared;
            }
        }

        if (intersectionIndex >= 0)
        {
            boundary.RemoveRange(intersectionIndex + 1, boundaryCount - intersectionIndex - 1);
            if (GetDistanceSquared(boundary[^1], nearestIntersection) > 1e-12)
            {
                boundary.Add(nearestIntersection);
            }
        }

        if (GetDistanceSquared(boundary[^1], point) > 1e-12)
        {
            boundary.Add(point);
        }
    }

    private static bool TryGetSegmentIntersection
    (
        InkPoint2D firstStart,
        InkPoint2D firstEnd,
        InkPoint2D secondStart,
        InkPoint2D secondEnd,
        out InkPoint2D intersection
    ) =>
        TryGetSegmentIntersection
        (
            firstStart,
            firstEnd,
            secondStart,
            secondEnd,
            Math.Min(secondStart.X, secondEnd.X),
            Math.Max(secondStart.X, secondEnd.X),
            Math.Min(secondStart.Y, secondEnd.Y),
            Math.Max(secondStart.Y, secondEnd.Y),
            secondEnd.X - secondStart.X,
            secondEnd.Y - secondStart.Y,
            out intersection
        );

    private static bool TryGetSegmentIntersection
    (
        InkPoint2D firstStart,
        double firstMinX,
        double firstMaxX,
        double firstMinY,
        double firstMaxY,
        double firstX,
        double firstY,
        InkPoint2D secondStart,
        double secondMinX,
        double secondMaxX,
        double secondMinY,
        double secondMaxY,
        double secondX,
        double secondY,
        out InkPoint2D intersection
    )
    {
        if (firstMaxX < secondMinX ||
            secondMaxX < firstMinX ||
            firstMaxY < secondMinY ||
            secondMaxY < firstMinY)
        {
            intersection = default;
            return false;
        }

        return TryGetSegmentIntersection
        (
            firstStart,
            firstX,
            firstY,
            secondStart,
            secondX,
            secondY,
            out intersection
        );
    }

    private static bool TryGetSegmentIntersection
    (
        InkPoint2D firstStart,
        InkPoint2D firstEnd,
        InkPoint2D secondStart,
        InkPoint2D secondEnd,
        double secondMinX,
        double secondMaxX,
        double secondMinY,
        double secondMaxY,
        double secondX,
        double secondY,
        out InkPoint2D intersection
    )
    {
        if (Math.Max(firstStart.X, firstEnd.X) < secondMinX ||
            secondMaxX < Math.Min(firstStart.X, firstEnd.X) ||
            Math.Max(firstStart.Y, firstEnd.Y) < secondMinY ||
            secondMaxY < Math.Min(firstStart.Y, firstEnd.Y))
        {
            intersection = default;
            return false;
        }

        double firstX = firstEnd.X - firstStart.X;
        double firstY = firstEnd.Y - firstStart.Y;
        return TryGetSegmentIntersection
        (
            firstStart,
            firstX,
            firstY,
            secondStart,
            secondX,
            secondY,
            out intersection
        );
    }

    private static bool TryGetSegmentIntersection
    (
        InkPoint2D firstStart,
        double firstX,
        double firstY,
        InkPoint2D secondStart,
        double secondX,
        double secondY,
        out InkPoint2D intersection
    )
    {
        double denominator = (firstX * secondY) - (firstY * secondX);
        if (Math.Abs(denominator) <= 1e-9)
        {
            intersection = default;
            return false;
        }

        double startX = secondStart.X - firstStart.X;
        double startY = secondStart.Y - firstStart.Y;
        double firstAmount = ((startX * secondY) - (startY * secondX)) / denominator;
        double secondAmount = ((startX * firstY) - (startY * firstX)) / denominator;
        const double endpointTolerance = 1e-6;
        if (firstAmount <= endpointTolerance || firstAmount >= 1 - endpointTolerance ||
            secondAmount <= endpointTolerance || secondAmount >= 1 - endpointTolerance)
        {
            intersection = default;
            return false;
        }

        intersection = new InkPoint2D
        (
            firstStart.X + (firstAmount * firstX),
            firstStart.Y + (firstAmount * firstY)
        );
        return true;
    }

    private static IReadOnlyList<InkPoint2D> BuildNormalOffsetOutline(IReadOnlyList<RawPoint> samples)
    {
        var left = new List<InkPoint2D>(samples.Count);
        var right = new List<InkPoint2D>(samples.Count);

        InkPoint2D previousNormal = GetSegmentNormal(samples[0].Position, samples[1].Position);
        for (int index = 0; index < samples.Count; index++)
        {
            InkPoint2D nextNormal = index == samples.Count - 1
                ? previousNormal
                : GetSegmentNormal(samples[index].Position, samples[index + 1].Position);
            InkPoint2D offset = GetJoinOffset(previousNormal, nextNormal, samples[index].HalfWidth);
            left.Add(new InkPoint2D(samples[index].Position.X + offset.X, samples[index].Position.Y + offset.Y));
            right.Add(new InkPoint2D(samples[index].Position.X - offset.X, samples[index].Position.Y - offset.Y));
            previousNormal = nextNormal;
        }

        var outline = new List<InkPoint2D>((samples.Count * 2) + 18);
        outline.AddRange(left);
        AddRoundCap(outline, samples[^1], left[^1], right[^1], 8);
        for (int index = right.Count - 1; index >= 0; index--)
        {
            outline.Add(right[index]);
        }

        AddRoundCap(outline, samples[0], right[0], left[0], 8);
        return outline;
    }

    private static InkPoint2D GetSampleTangent(IReadOnlyList<RawPoint> samples, int index)
    {
        InkPoint2D start = index == 0 ? samples[0].Position : samples[index - 1].Position;
        InkPoint2D end = index == samples.Count - 1 ? samples[^1].Position : samples[index + 1].Position;
        double dx = end.X - start.X;
        double dy = end.Y - start.Y;
        double length = Math.Sqrt((dx * dx) + (dy * dy));
        if (length >= 1e-6)
        {
            return new InkPoint2D(dx / length, dy / length);
        }

        if (index > 0)
        {
            return GetDirection(samples[index - 1].Position, samples[index].Position);
        }

        return GetDirection(samples[index].Position, samples[index + 1].Position);
    }

    private static InkPoint2D GetDirection(InkPoint2D start, InkPoint2D end)
    {
        double dx = end.X - start.X;
        double dy = end.Y - start.Y;
        double length = Math.Sqrt((dx * dx) + (dy * dy));
        return length < 1e-6 ? new InkPoint2D(1, 0) : new InkPoint2D(dx / length, dy / length);
    }

    private static InkPoint2D Negate(InkPoint2D point) => new(-point.X, -point.Y);

    private static InkPoint2D PlaceTemplatePoint(RawPoint sample, InkPoint2D templatePoint) => new
    (
        sample.Position.X + (templatePoint.X * sample.HalfWidth),
        sample.Position.Y + (templatePoint.Y * sample.HalfWidth)
    );

    private static void AddTemplateArc
    (
        List<InkPoint2D> output,
        RawPoint sample,
        int startIndex,
        int endIndex,
        InkPoint2D preferredDirection
    )
    {
        int step = GetMaximumDirectionProjection(sample, startIndex, endIndex, 1, preferredDirection) >=
                   GetMaximumDirectionProjection(sample, startIndex, endIndex, -1, preferredDirection)
            ? 1
            : -1;
        for (int index = (startIndex + step + PenCapTemplate.Length) % PenCapTemplate.Length;
             index != endIndex;
             index = (index + step + PenCapTemplate.Length) % PenCapTemplate.Length)
        {
            AppendBoundaryPoint(output, PlaceTemplatePoint(sample, PenCapTemplate[index]));
        }
    }

    private static double GetMaximumDirectionProjection
    (
        RawPoint sample,
        int startIndex,
        int endIndex,
        int step,
        InkPoint2D direction
    )
    {
        double maximumProjection = double.NegativeInfinity;
        int index = startIndex;
        while (true)
        {
            InkPoint2D point = PlaceTemplatePoint(sample, PenCapTemplate[index]);
            double projection = ((point.X - sample.Position.X) * direction.X) +
                                ((point.Y - sample.Position.Y) * direction.Y);
            maximumProjection = Math.Max(maximumProjection, projection);
            if (index == endIndex)
            {
                return maximumProjection;
            }

            index = (index + step + PenCapTemplate.Length) % PenCapTemplate.Length;
        }
    }

    private static IReadOnlyList<InkPoint2D> RemoveConsecutiveDuplicates(List<InkPoint2D> points)
    {
        var result = new List<InkPoint2D>(points.Count);
        foreach (InkPoint2D point in points)
        {
            if (result.Count == 0 || GetDistanceSquared(result[^1], point) > 1e-12)
            {
                result.Add(point);
            }
        }

        if (result.Count > 1 && GetDistanceSquared(result[0], result[^1]) <= 1e-12)
        {
            result.RemoveAt(result.Count - 1);
        }

        return result;
    }

    private static InkPoint2D GetSegmentNormal(InkPoint2D start, InkPoint2D end)
    {
        double dx = end.X - start.X;
        double dy = end.Y - start.Y;
        double length = Math.Sqrt((dx * dx) + (dy * dy));
        return length < 1e-6 ? new InkPoint2D(0, 1) : new InkPoint2D(-dy / length, dx / length);
    }

    private static InkPoint2D GetJoinOffset(InkPoint2D previousNormal, InkPoint2D nextNormal, double halfWidth)
    {
        double x = previousNormal.X + nextNormal.X;
        double y = previousNormal.Y + nextNormal.Y;
        double length = Math.Sqrt((x * x) + (y * y));
        if (length < 1e-6)
        {
            return new InkPoint2D(nextNormal.X * halfWidth, nextNormal.Y * halfWidth);
        }

        x /= length;
        y /= length;
        double denominator = Math.Abs((x * nextNormal.X) + (y * nextNormal.Y));
        double scale = halfWidth / Math.Max(0.5, denominator);
        scale = Math.Min(scale, halfWidth * 1.6);
        return new InkPoint2D(x * scale, y * scale);
    }

    private static void AddRoundCap
        (List<InkPoint2D> output, RawPoint center, InkPoint2D start, InkPoint2D end, int steps)
    {
        double startAngle = Math.Atan2(start.Y - center.Position.Y, start.X - center.Position.X);
        double endAngle = Math.Atan2(end.Y - center.Position.Y, end.X - center.Position.X);
        while (endAngle <= startAngle)
        {
            endAngle += Math.PI * 2;
        }

        if (endAngle - startAngle > Math.PI * 1.5)
        {
            endAngle -= Math.PI * 2;
        }

        for (int index = 1; index < steps; index++)
        {
            double angle = startAngle + ((endAngle - startAngle) * index / steps);
            output.Add
            (
                new InkPoint2D
                (
                    center.Position.X + (Math.Cos(angle) * center.HalfWidth),
                    center.Position.Y + (Math.Sin(angle) * center.HalfWidth)
                )
            );
        }
    }

    private static IReadOnlyList<InkPoint2D> RepairSampleCoverage
    (
        IReadOnlyList<InkPoint2D> outline,
        IReadOnlyList<RawPoint> samples,
        IReadOnlyList<bool> overlaps
    )
    {
        List<InkPoint2D>? repairedOutline = null;
        double outlineArea = GetSignedArea(outline);
        var coverage = new CoverageIndex(outline);
        var repairs = new List<(RawPoint Sample, IReadOnlyList<InkPoint2D> Cap)>();
        for (int i = 1; i < samples.Count; i++)
        {
            RawPoint sample = samples[i];
            if (!overlaps[i] || IsFilledByNonZeroWinding(coverage, sample.Position))
            {
                continue;
            }

            bool alreadyRepaired = false;
            foreach (var (center, cap) in repairs)
            {
                if (Math.Abs(sample.Position.X - center.Position.X) <= center.HalfWidth &&
                    Math.Abs(sample.Position.Y - center.Position.Y) <= center.HalfWidth &&
                    IsFilledByNonZeroWinding(cap, sample.Position))
                {
                    alreadyRepaired = true;
                    break;
                }
            }

            if (!alreadyRepaired)
            {
                double spacing = sample.DistanceFrom(samples[i - 1]);
                if (i + 1 < samples.Count)
                {
                    spacing = Math.Min(spacing, sample.DistanceFrom(samples[i + 1]));
                }
                // 兼容轮廓只修补中心，不让补丁在相邻采样间堆叠。
                // 模板纵向最大偏移约为 0.8，限制补丁纵向偏移至约半个 DIP。
                const double maxRepairRadius = 0.5 / 0.8;
                double radius = Math.Min(sample.HalfWidth, Math.Min(spacing / 2, maxRepairRadius));
                IReadOnlyList<InkPoint2D> cap = PlacePenCap(sample.Position, radius);
                AppendCoveragePenCap(outline, outlineArea, cap, ref repairedOutline);
                repairs.Add((sample, cap));
            }
        }

        return repairedOutline ?? outline;
    }

    private static void AppendCoveragePenCap
    (
        IReadOnlyList<InkPoint2D> outline,
        double outlineArea,
        IReadOnlyList<InkPoint2D> penCap,
        ref List<InkPoint2D>? repairedOutline
    )
    {
        repairedOutline ??= new List<InkPoint2D>(outline.Count + PenCapTemplate.Length + 3);
        if (repairedOutline.Count == 0)
        {
            repairedOutline.AddRange(outline);
        }

        // 扫掠单元已包含此笔帽，桥接边只用于修复兼容轮廓。
        bool reversePenCap = Math.Sign(GetSignedArea(penCap)) != Math.Sign(outlineArea);
        InkPoint2D bridgeStart = repairedOutline[0];
        InkPoint2D penCapStart = reversePenCap ? penCap[^1] : penCap[0];
        repairedOutline.Add(bridgeStart);
        repairedOutline.Add(penCapStart);

        if (reversePenCap)
        {
            for (int index = penCap.Count - 2; index >= 0; index--)
            {
                repairedOutline.Add(penCap[index]);
            }
        }
        else
        {
            for (int index = 1; index < penCap.Count; index++)
            {
                repairedOutline.Add(penCap[index]);
            }
        }

        repairedOutline.Add(penCapStart);
        repairedOutline.Add(bridgeStart);
    }

    private static bool IsFilledByNonZeroWinding
    (
        IReadOnlyList<InkPoint2D> polygon,
        InkPoint2D point
    )
    {
        int windingNumber = 0;
        IReadOnlyList<int>? edges = (polygon as CoverageIndex)?.GetEdges(point.Y);
        int edgeCount = edges?.Count ?? polygon.Count;
        for (int candidate = 0; candidate < edgeCount; candidate++)
        {
            int index = edges is null ? candidate : edges[candidate];
            InkPoint2D start = polygon[index];
            InkPoint2D end = polygon[(index + 1) % polygon.Count];
            if (GetDistanceToSegmentSquared(point, start, end) <= 1e-12)
            {
                return true;
            }

            if (start.Y <= point.Y)
            {
                if (end.Y > point.Y && Cross(start, end, point) > 0)
                {
                    windingNumber++;
                }
            }
            else if (end.Y <= point.Y && Cross(start, end, point) < 0)
            {
                windingNumber--;
            }
        }

        return windingNumber != 0;
    }

    private static double GetSignedArea(IReadOnlyList<InkPoint2D> polygon)
    {
        double twiceArea = 0;
        for (int index = 0; index < polygon.Count; index++)
        {
            InkPoint2D current = polygon[index];
            InkPoint2D next = polygon[(index + 1) % polygon.Count];
            twiceArea += (current.X * next.Y) - (next.X * current.Y);
        }

        return twiceArea / 2;
    }

    private static IReadOnlyList<InkPoint2D> PlacePenCap(InkPoint2D center, double halfWidth)
    {
        var points = new InkPoint2D[PenCapTemplate.Length];
        for (int index = 0; index < PenCapTemplate.Length; index++)
        {
            InkPoint2D templatePoint = PenCapTemplate[index];
            points[index] = new InkPoint2D
            (
                center.X + (templatePoint.X * halfWidth),
                center.Y + (templatePoint.Y * halfWidth)
            );
        }

        return points;
    }

    private static void AddPenCap(List<InkPoint2D> output, InkPoint2D center, double halfWidth)
    {
        foreach (InkPoint2D templatePoint in PenCapTemplate)
        {
            output.Add
            (
                new InkPoint2D
                (
                    center.X + (templatePoint.X * halfWidth),
                    center.Y + (templatePoint.Y * halfWidth)
                )
            );
        }
    }

    private static IReadOnlyList<InkPoint2D> BuildConvexHull(List<InkPoint2D> points)
    {
        if (points.Count <= 1)
        {
            return points;
        }

        points.Sort
        (static (left, right) =>
            {
                int xComparison = left.X.CompareTo(right.X);
                return xComparison != 0 ? xComparison : left.Y.CompareTo(right.Y);
            }
        );

        var hull = new List<InkPoint2D>(points.Count * 2);
        foreach (InkPoint2D point in points)
        {
            while (hull.Count >= 2 && Cross(hull[^2], hull[^1], point) <= 0)
            {
                hull.RemoveAt(hull.Count - 1);
            }

            hull.Add(point);
        }

        int lowerCount = hull.Count;
        for (int index = points.Count - 2; index >= 0; index--)
        {
            InkPoint2D point = points[index];
            while (hull.Count > lowerCount && Cross(hull[^2], hull[^1], point) <= 0)
            {
                hull.RemoveAt(hull.Count - 1);
            }

            hull.Add(point);
        }

        hull.RemoveAt(hull.Count - 1);
        return hull;
    }

    private static double Dot(InkPoint2D first, InkPoint2D second) =>
        (first.X * second.X) + (first.Y * second.Y);

    private static double Cross(InkPoint2D first, InkPoint2D second) =>
        (first.X * second.Y) - (first.Y * second.X);

    private static double Cross(InkPoint2D origin, InkPoint2D first, InkPoint2D second) =>
        Cross
        (
            new InkPoint2D(first.X - origin.X, first.Y - origin.Y),
            new InkPoint2D(second.X - origin.X, second.Y - origin.Y)
        );
}
