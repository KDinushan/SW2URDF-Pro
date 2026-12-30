/*
Addition to SW2URDF (MIT license).
Developed by Kaushika Dinushan. Copyright (c) 2026 Kaushika Dinushan.

Link frames and joint axes.
- Position: the joint origin is the point of the picked reference axis that is closest to the
  coordinate system origin. A URDF joint turns about a line through its origin, so an origin that is
  off the axis gives a shifted joint.
- Direction: SolidWorks reference axes have no meaningful direction (it depends on how the axis was
  made). The sign is taken from the joint's coordinate system: along its +Y, or along +Z / +X when
  the axis is perpendicular to Y.
- Mass and mesh use the same frame as the joint.
*/

using MathNet.Numerics.LinearAlgebra;
using SolidWorks.Interop.sldworks;
using SolidWorks.Interop.swconst;
using SW2URDF.URDF;
using SW2URDF.Utilities;
using System;
using System.Collections.Generic;
using System.IO;

namespace SW2URDF.URDFExport
{
    public partial class ExportHelper
    {
        // The base link has a coordinate system but no joint axis
        private Link frameBaseLink;

        // Link frame that the mass values of each link belong to
        private readonly Dictionary<Link, double[]> massFrames = new Dictionary<Link, double[]>();

        // CreateJoint read the limits from a limit mate
        private bool limitsFromMates;

        // Problems during the last export (missing meshes and so on), shown at the end
        public readonly List<string> ExportProblems = new List<string>();
        public bool LastExportSucceeded { get; private set; }

        private bool HasRefAxis(Link link)
        {
            if (link == null || link == frameBaseLink || link.Joint == null) return false;
            string an = link.Joint.AxisName;
            return link.Joint.Type != "fixed" && !IsNotSelected(an) && an != "None" &&
                !ProNames.IsAuto(an) && !ProNames.IsCsAxis(an);
        }

        // Link frame in assembly space: the coordinate system, moved onto the joint axis if needed.
        public MathTransform GetLinkFrameTransform(Link link)
        {
            MathTransform cs = GetCoordinateSystemTransform(link.Joint.CoordinateSystemName);
            if (cs == null || !HasRefAxis(link) || link.Joint.Type == "prismatic") return cs;
            double[] point, dir;
            if (!GetRefAxisLine(link.Joint.AxisName, out point, out dir)) return cs;

            double[] d = ToDoubles(cs.ArrayData);
            double t = (d[9] - point[0]) * dir[0] + (d[10] - point[1]) * dir[1] + (d[11] - point[2]) * dir[2];
            double[] foot = { point[0] + t * dir[0], point[1] + t * dir[1], point[2] + t * dir[2] };
            double off = Math.Sqrt(Math.Pow(foot[0] - d[9], 2) + Math.Pow(foot[1] - d[10], 2) + Math.Pow(foot[2] - d[11], 2));
            if (off < 1e-9) return cs;
            d[9] = foot[0]; d[10] = foot[1]; d[11] = foot[2];
            return (MathTransform)swMath.CreateTransform(d);
        }

        // Unit axis in the link frame, before the user's "reverse" option. +Y wins, then +Z, then +X.
        public static double[] OrientAxis(double[] local)
        {
            const double perpendicular = 0.1;   // about 6 degrees
            double key = Math.Abs(local[1]) > perpendicular ? local[1]
                : (Math.Abs(local[2]) > perpendicular ? local[2] : local[0]);
            return key < 0 ? new[] { -local[0], -local[1], -local[2] } : (double[])local.Clone();
        }

        // Null when the joint has no usable axis (fixed, or nothing picked).
        private double[] ComputeJointAxis(Link link, Matrix<double> frame)
        {
            Joint joint = link.Joint;
            if (joint.Type == "fixed") return null;
            double[] axis = null;
            if (ProNames.IsCsAxis(joint.AxisName))
            {
                axis = ProNames.CsAxisVector(joint.AxisName);
            }
            else if (HasRefAxis(link))
            {
                double[] point, dir;
                if (!GetRefAxisLine(joint.AxisName, out point, out dir))
                {
                    throw new Exception("Reference axis \"" + joint.AxisName + "\" of joint \"" + joint.Name + "\" was not found");
                }
                axis = OrientAxis(MathOps.Threshold(Unit(Rotate(frame.Inverse(), dir)), 1e-12));
            }
            if (axis == null) return null;
            double sign = joint.ReverseAxis ? -1 : 1;
            for (int i = 0; i < 3; i++) axis[i] = axis[i] == 0 ? 0 : sign * axis[i];
            return axis;
        }

        // Joint origin (in the parent link frame) and axis from the model geometry.
        private void LocalizeJoint(Link parent, Link child, bool updateAxis = true)
        {
            Matrix<double> parentFrame = MathOps.GetTransformation(GetLinkFrameTransform(parent));
            Matrix<double> childFrame = MathOps.GetTransformation(GetLinkFrameTransform(child));
            Matrix<double> rel = parentFrame.Inverse() * childFrame;
            // Only numerical noise (1e-12) is rounded off
            child.Joint.Origin.SetXYZ(MathOps.Threshold(MathOps.GetXYZ(rel), 1e-12));
            child.Joint.Origin.SetRPY(MathOps.Threshold(MathOps.GetRPY(rel), 1e-12));
            if (updateAxis)
            {
                double[] axis = ComputeJointAxis(child, childFrame);
                if (axis != null) child.Joint.Axis.SetXYZ(axis);
            }
        }

        // Used by the export form when the coordinate system, axis or direction of a joint is changed there.
        public void RefreshJoint(Link parent, Link link, IEnumerable<Link> children)
        {
            LocalizeJoint(parent, link);
            foreach (Link child in children) LocalizeJoint(link, child, false);
            // Weighing takes seconds on a large assembly, so only when the link frame really moved
            double[] old;
            double[] now = ToDoubles(GetLinkFrameTransform(link).ArrayData);
            bool moved = !massFrames.TryGetValue(link, out old);
            for (int i = 0; !moved && i < 12; i++) moved = Math.Abs(old[i] - now[i]) > 1e-9;
            if (ComputeInertialValues && moved) ComputeInertialProperties(link);
        }

        // Finds a feature by name without touching the user's selection.
        private static Feature FindFeature(ModelDoc2 doc, string name, string typeName, string selectType)
        {
            Feature f = null;
            try
            {
                int type = doc.GetType();
                if (type == (int)swDocumentTypes_e.swDocASSEMBLY) f = ((AssemblyDoc)doc).FeatureByName(name) as Feature;
                else if (type == (int)swDocumentTypes_e.swDocPART) f = ((PartDoc)doc).FeatureByName(name) as Feature;
            }
            catch (Exception e) { logger.Warn("FeatureByName failed for " + name + ": " + e.Message); }
            if (f != null && f.GetTypeName2() == typeName) return f;
            if (!doc.Extension.SelectByID2(name, selectType, 0, 0, 0, false, 0, null, 0)) return null;
            f = ((SelectionMgr)doc.SelectionManager).GetSelectedObject6(1, -1) as Feature;
            doc.ClearSelection2(true);
            return f;
        }

        // A coordinate system or axis inside a flexible sub-assembly is read in the pose of the
        // sub-assembly's own file, which can differ from the pose in this assembly.
        private bool IsInFlexibleSubassembly(string name)
        {
            string comp = name == null ? null : GetComponentRefGeoNames(name)["component"];
            if (string.IsNullOrEmpty(comp)) return false;
            foreach (object o in ((AssemblyDoc)ActiveSWModel).GetComponents(false) as object[] ?? new object[0])
            {
                Component2 c = (Component2)o;
                if (c.Name2 == comp) return c.Solving == (int)swComponentSolvingOption_e.swComponentFlexibleSolving;
            }
            return false;
        }

        // SolidWorks wrote the binary STL in assembly coordinates (metres). Move it into the link frame.
        // Also clears the SolidWorks header, like CorrectSTLMesh. Returns the number of triangles.
        public static int TransformStl(string filename, Matrix<double> assemblyToLink)
        {
            byte[] b = File.ReadAllBytes(filename);
            long n = b.Length < 84 ? -1L : (long)BitConverter.ToUInt32(b, 80);
            if (n < 0 || b.Length < 84 + 50 * n) throw new Exception("not a complete binary STL file");
            double[,] m = assemblyToLink.ToArray();
            Array.Clear(b, 0, 80);
            for (long i = 0; i < n; i++)
            {
                for (int v = 0; v < 4; v++)   // normal, then three corners
                {
                    int at = (int)(84 + 50 * i + 12 * v);
                    double x = BitConverter.ToSingle(b, at), y = BitConverter.ToSingle(b, at + 4), z = BitConverter.ToSingle(b, at + 8);
                    double w = v == 0 ? 0 : 1;
                    for (int r = 0; r < 3; r++)
                    {
                        float q = (float)(m[r, 0] * x + m[r, 1] * y + m[r, 2] * z + m[r, 3] * w);
                        Buffer.BlockCopy(BitConverter.GetBytes(q), 0, b, at + 4 * r, 4);
                    }
                }
            }
            File.WriteAllBytes(filename, b);
            return (int)n;
        }

        // "My_Robot.SLDASM" is not a valid ROS package name
        public static string CleanPackageName(string name)
        {
            name = (name ?? "").Trim();
            foreach (string ext in new[] { ".SLDASM", ".SLDPRT", ".URDF" })
            {
                if (name.Length > ext.Length && name.EndsWith(ext, StringComparison.OrdinalIgnoreCase))
                {
                    name = name.Substring(0, name.Length - ext.Length);
                }
            }
            return name.Replace(' ', '_');
        }
    }
}
