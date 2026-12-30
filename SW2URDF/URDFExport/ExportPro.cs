/*
Additions to SW2URDF (fork of SW2URDF 1.6.1, MIT license, Copyright (c) 2015 Stephen Brawner).
Developed and modified by Kaushika Dinushan. Copyright (c) 2026 Kaushika Dinushan.

- Exact joint axes from the joint coordinate system ("CS +Y" etc.) and an "Assembly Origin" choice.
- "Most specific assignment wins": a part picked for link B is removed from link A even if A holds
  the whole sub-assembly (mesh and mass).
- Mass from MassProperty2 with a verified inertia sign and a coordinate-system direction self-check.
- Checks before export (hole/pin vs joint, axis line vs CS, limits include 0, mimic, empty / zero-mass
  links, parts in no link or in two links, CS inside a sub-component, total mass) and export_report.txt.
- <closed_loop> tags from reference points named LOOP_<loop>__<link>.
*/

using MathNet.Numerics.LinearAlgebra;
using MathNet.Numerics.LinearAlgebra.Double;
using SolidWorks.Interop.sldworks;
using SolidWorks.Interop.swconst;
using SW2URDF.URDF;
using SW2URDF.Utilities;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;

namespace SW2URDF.URDFExport
{
    public static class ProNames
    {
        public const string NotSelected = "(choose)";
        public const string AutoGenerate = "Automatically Generate";
        public const string AutoDetect = "Automatically Detect";
        public const string AssemblyOrigin = "Assembly Origin";
        public const string DefaultAxis = "CS +Y";
        public const string LoopPrefix = "LOOP_";
        public const string LoopSeparator = "__";

        public static readonly string[] CsAxes = { "CS +X", "CS -X", "CS +Y", "CS -Y", "CS +Z", "CS -Z" };

        public static bool IsAuto(string name)
        {
            return name == AutoGenerate || name == AutoDetect;
        }

        public static bool IsCsAxis(string name)
        {
            return name != null && Array.IndexOf(CsAxes, name) >= 0;
        }

        public static double[] CsAxisVector(string name)
        {
            switch (name)
            {
                case "CS +X": return new double[] { 1, 0, 0 };
                case "CS -X": return new double[] { -1, 0, 0 };
                case "CS +Y": return new double[] { 0, 1, 0 };
                case "CS -Y": return new double[] { 0, -1, 0 };
                case "CS +Z": return new double[] { 0, 0, 1 };
                case "CS -Z": return new double[] { 0, 0, -1 };
                default: return null;
            }
        }
    }

    public class ProFinding
    {
        public string Level;   // ERROR | WARN | OK | INFO
        public string Item;
        public string Message;

        public ProFinding(string level, string item, string message)
        {
            Level = level; Item = item; Message = message;
        }

        public override string ToString()
        {
            return "[" + Level.PadRight(5) + "] " + Item + ": " + Message;
        }
    }

    public class ProReport
    {
        public readonly List<ProFinding> Findings = new List<ProFinding>();
        public readonly List<string> JointRows = new List<string>();
        public readonly List<string> LinkRows = new List<string>();
        public readonly List<string> Notes = new List<string>();

        public void Add(string level, string item, string message)
        {
            Findings.Add(new ProFinding(level, item, message));
        }

        public int Count(string level)
        {
            return Findings.Count(f => f.Level == level);
        }

        public string Summary()
        {
            return string.Format("{0} errors, {1} warnings, {2} ok", Count("ERROR"), Count("WARN"), Count("OK"));
        }

        public string ToText(string assemblyName, string packageDir)
        {
            StringBuilder sb = new StringBuilder();
            sb.AppendLine("SW2URDF Pro export report");
            sb.AppendLine(Credits.DevelopedBy + ". " + Credits.BasedOn + ".");
            sb.AppendLine("Exporter build: " + Versioning.Version.GetCommitVersion() + " / " + Versioning.Version.GetBuildVersion());
            sb.AppendLine("Assembly: " + assemblyName);
            if (!string.IsNullOrEmpty(packageDir))
            {
                sb.AppendLine("Package: " + packageDir);
            }
            sb.AppendLine("Result: " + Summary());
            sb.AppendLine();
            if (Notes.Count > 0)
            {
                sb.AppendLine("== Conventions and self-checks");
                foreach (string n in Notes) sb.AppendLine("  " + n);
                sb.AppendLine();
            }
            foreach (string level in new[] { "ERROR", "WARN", "INFO", "OK" })
            {
                List<ProFinding> list = Findings.Where(f => f.Level == level).ToList();
                if (list.Count == 0) continue;
                sb.AppendLine("== " + level + " (" + list.Count + ")");
                foreach (ProFinding f in list) sb.AppendLine("  " + f.Item + ": " + f.Message);
                sb.AppendLine();
            }
            if (JointRows.Count > 0)
            {
                sb.AppendLine("== Joints (origin in parent frame, mm and deg)");
                foreach (string r in JointRows) sb.AppendLine("  " + r);
                sb.AppendLine();
            }
            if (LinkRows.Count > 0)
            {
                sb.AppendLine("== Links (COM in link frame, mm)");
                foreach (string r in LinkRows) sb.AppendLine("  " + r);
                sb.AppendLine();
            }
            return sb.ToString();
        }
    }

    public class ClosedLoopTag
    {
        public string Name;
        public string Type;        // "pin" (points coincide) or "rod" (fixed distance)
        public double Length;
        public string LinkA, LinkB;
        public double[] PointA, PointB;   // in each link's frame, metres
    }

    // Which leaf parts end up in which link. The most specific pick wins.
    public class LinkMembership
    {
        public readonly Dictionary<Link, List<Component2>> Leaves = new Dictionary<Link, List<Component2>>();
        public readonly HashSet<Link> HasExclusions = new HashSet<Link>();
        public readonly List<string> Unassigned = new List<string>();
        public readonly List<ProFinding> Findings = new List<ProFinding>();

        public static List<Link> Flatten(Link baseLink)
        {
            List<Link> result = new List<Link>();
            Stack<Link> stack = new Stack<Link>();
            stack.Push(baseLink);
            while (stack.Count > 0)
            {
                Link l = stack.Pop();
                result.Add(l);
                for (int i = l.Children.Count - 1; i >= 0; i--) stack.Push(l.Children[i]);
            }
            return result;
        }

        public static LinkMembership Compute(ModelDoc2 model, List<Link> links)
        {
            LinkMembership m = new LinkMembership();
            Dictionary<string, Link> owner = new Dictionary<string, Link>();
            foreach (Link l in links)
            {
                m.Leaves[l] = new List<Component2>();
                if (l.SWComponents == null) continue;
                foreach (Component2 c in l.SWComponents)
                {
                    if (c == null) continue;
                    string n = c.Name2;
                    Link other;
                    if (owner.TryGetValue(n, out other))
                    {
                        if (other != l)
                        {
                            m.Findings.Add(new ProFinding("ERROR", n,
                                "Picked for two links: " + other.Name + " and " + l.Name + ". It is kept in " + other.Name + " only."));
                        }
                        continue;
                    }
                    owner[n] = l;
                }
            }

            object[] all = ((AssemblyDoc)model).GetComponents(false) as object[];
            if (all == null) return m;
            Dictionary<string, int> overrideCount = new Dictionary<string, int>();
            foreach (object o in all)
            {
                Component2 c = o as Component2;
                if (c == null || c.IsSuppressed()) continue;
                object[] kids = c.GetChildren() as object[];
                if (kids != null && kids.Length > 0) continue;   // not a leaf

                Link first = null;
                List<Link> farther = new List<Link>();
                for (Component2 p = c; p != null; p = p.GetParent())
                {
                    Link l;
                    if (owner.TryGetValue(p.Name2, out l))
                    {
                        if (first == null) first = l;
                        else if (l != first && !farther.Contains(l)) farther.Add(l);
                    }
                }
                if (first == null)
                {
                    bool hidden = false;
                    try { hidden = c.IsHidden(true) || c.IsEnvelope(); } catch { }
                    if (!hidden) m.Unassigned.Add(c.Name2);
                    continue;
                }
                m.Leaves[first].Add(c);
                foreach (Link l in farther)
                {
                    m.HasExclusions.Add(l);
                    string key = l.Name + " -> " + first.Name;
                    int k; overrideCount.TryGetValue(key, out k); overrideCount[key] = k + 1;
                }
            }
            foreach (KeyValuePair<string, int> kv in overrideCount)
            {
                string[] parts = kv.Key.Split(new[] { " -> " }, StringSplitOptions.None);
                m.Findings.Add(new ProFinding("INFO", parts[1],
                    kv.Value + " part(s) picked directly for " + parts[1] + " are removed from " + parts[0] +
                    " (which holds their sub-assembly). Most specific pick wins."));
            }
            return m;
        }
    }

    public partial class ExportHelper
    {
        private LinkMembership membership;
        private bool autoGenerationApproved;
        private int inertiaVerifiedTensor, inertiaVerifiedProducts, inertiaNoProducts, inertiaUnverified;
        private double csCheckMaxErr = -1, csCheckMaxAltErr = -1;
        private int csCheckCount;
        private MassProperty2 massTool;                 // one for all links, see StartMassTool
        private double assemblyMass = -1, assemblyVisibleMass = -1;
        private readonly Dictionary<string, List<double[]>> cylinderCache = new Dictionary<string, List<double[]>>();

        public ProReport LastReport { get; private set; }

        #region Names and transforms

        private static bool IsNotSelected(string name)
        {
            return string.IsNullOrWhiteSpace(name) || name == ProNames.NotSelected;
        }

        private MathTransform IdentityTransform()
        {
            double[] data = { 1, 0, 0, 0, 1, 0, 0, 0, 1, 0, 0, 0, 1, 0, 0, 0 };
            return (MathTransform)swMath.CreateTransform(data);
        }

        // Link frame in assembly space (column vectors, p_asm = M * p_link)
        public Matrix<double> GetLinkFrame(Link link)
        {
            MathTransform t = GetLinkFrameTransform(link);
            return t == null ? null : MathOps.GetTransformation(t);
        }

        private static double[] Apply(Matrix<double> m, double[] p)
        {
            Vector<double> v = m * new DenseVector(new[] { p[0], p[1], p[2], 1.0 });
            return new[] { v[0], v[1], v[2] };
        }

        private static double[] Rotate(Matrix<double> m, double[] p)
        {
            Vector<double> v = m * new DenseVector(new[] { p[0], p[1], p[2], 0.0 });
            return new[] { v[0], v[1], v[2] };
        }

        private static double Dot(double[] a, double[] b) { return a[0] * b[0] + a[1] * b[1] + a[2] * b[2]; }

        private static double[] Unit(double[] a)
        {
            double n = Math.Sqrt(Dot(a, a));
            return n > 0 ? new[] { a[0] / n, a[1] / n, a[2] / n } : a;
        }

        private static double DistPointLine(double[] p, double[] o, double[] dir)
        {
            double[] d = Unit(dir);
            double[] v = { p[0] - o[0], p[1] - o[1], p[2] - o[2] };
            double t = Dot(v, d);
            return Math.Sqrt(Math.Max(0, Dot(v, v) - t * t));
        }

        private static double[] ToDoubles(object o)
        {
            if (o == null) return null;
            Array a = o as Array;
            if (a == null) return null;
            double[] r = new double[a.Length];
            int i = 0;
            foreach (object x in a) r[i++] = Convert.ToDouble(x, CultureInfo.InvariantCulture);
            return r;
        }

        private static string Mm(double m) { return (m * 1000).ToString("0.000", CultureInfo.InvariantCulture); }
        private static string Deg(double r) { return (r * 180 / Math.PI).ToString("0.000", CultureInfo.InvariantCulture); }
        private static string G(double x) { return x.ToString("G6", CultureInfo.InvariantCulture); }

        // Asks once per export before the legacy automatic mode changes the model.
        private bool ConfirmAutoGeneration(string linkName, string what)
        {
            if (autoGenerationApproved) return true;
            string msg = "Link \"" + linkName + "\": " + what + " is set to \"Automatically Generate/Detect\".\r\n\r\n" +
                "This legacy mode CHANGES YOUR MODEL during export (fixes components, suppresses limit mates, " +
                "adds Origin_ / Axis_ sketches and features) and can give slightly shifted or rotated axes.\r\n\r\n" +
                "Recommended: press No, then pick the coordinate system at the joint pivot and an axis such as \"" +
                ProNames.DefaultAxis + "\".\r\n\r\nUse automatic generation for this export?";
            System.Windows.Forms.DialogResult r = System.Windows.Forms.MessageBox.Show(msg, "SW2URDF Pro",
                System.Windows.Forms.MessageBoxButtons.YesNo, System.Windows.Forms.MessageBoxIcon.Warning);
            autoGenerationApproved = r == System.Windows.Forms.DialogResult.Yes;
            if (!autoGenerationApproved)
            {
                ExportErrorWhy = "Export stopped. Link \"" + linkName + "\" uses automatic generation for its " + what +
                    ". Pick a coordinate system and an axis in the property manager.";
            }
            return autoGenerationApproved;
        }

        #endregion Names and transforms

        #region Membership and mass

        private void ComputeMembership(List<Link> links)
        {
            membership = LinkMembership.Compute(ActiveSWModel, links);
            cylinderCache.Clear();
            inertiaVerifiedTensor = inertiaVerifiedProducts = inertiaNoProducts = inertiaUnverified = 0;
            csCheckMaxErr = csCheckMaxAltErr = -1;
            csCheckCount = 0;
            massTool = null;
            assemblyMass = assemblyVisibleMass = -1;
        }

        // Leaf parts that make up this link (after "most specific wins").
        public List<Component2> EffectiveLeaves(Link link)
        {
            List<Component2> r;
            if (membership != null && membership.Leaves.TryGetValue(link, out r)) return r;
            return link.SWComponents ?? new List<Component2>();
        }

        // What to show / weigh for a link: the picked components, or the leaf parts when some of
        // its parts were taken by a more specific pick (sub-assembly mass overrides are then lost).
        public List<Component2> ComponentsForExport(Link link)
        {
            if (membership != null && membership.HasExclusions.Contains(link)) return EffectiveLeaves(link);
            return (link.SWComponents ?? new List<Component2>()).Where(c => c != null && !c.IsSuppressed()).ToList();
        }

        // Creating a mass property object makes SolidWorks weigh the whole assembly (3 to 30 s on the hand).
        // So one object is created per export and only its parts and coordinate system are changed.
        private bool StartMassTool()
        {
            // Parts that are still selected would limit the assembly mass to those parts
            ActiveSWModel.ClearSelection2(true);
            massTool = (MassProperty2)ActiveSWModel.Extension.CreateMassProperty2();
            if (massTool == null) return false;
            massTool.UseSystemUnits = true;
            massTool.IncludeHiddenBodiesOrComponents = false;
            massTool.Recalculate();
            assemblyVisibleMass = massTool.Mass;
            massTool.IncludeHiddenBodiesOrComponents = true;
            massTool.Recalculate();
            assemblyMass = massTool.Mass;
            logger.Info("Assembly mass " + G(assemblyMass * 1000) + " g, visible " + G(assemblyVisibleMass * 1000) + " g");
            return true;
        }

        // Weighs these parts. comInAssembly is their centre of mass in assembly coordinates; the
        // returned object gives all values in the frame cs.
        private MassProperty2 Weigh(List<Component2> comps, MathTransform cs, out double[] comInAssembly)
        {
            comInAssembly = null;
            if (massTool == null && !StartMassTool()) return null;
            ActiveSWModel.ClearSelection2(true);
            // Must be a typed COM array (VT_DISPATCH). SolidWorks 2025 crashes on a plain object[] here.
            massTool.SelectedItems = comps.Select(c => new DispatchWrapper(c)).ToArray();
            massTool.SetCoordinateSystem(IdentityTransform());
            massTool.Recalculate();
            comInAssembly = ToDoubles(massTool.CenterOfMass);
            massTool.SetCoordinateSystem(cs);
            massTool.Recalculate();
            return massTool;
        }

        // SolidWorks weighs the whole assembly, without an error, when it did not take the parts.
        private bool WeighingLooksWrong(Link link, double mass)
        {
            if (!(mass > 0)) return true;
            bool isWholeAssembly = membership != null && membership.Unassigned.Count == 0 &&
                membership.Leaves.Count(kv => kv.Value.Count > 0) <= 1;
            return !isWholeAssembly && Math.Abs(mass - assemblyMass) <= 1e-9 * assemblyMass;
        }

        // Stops SolidWorks from redrawing the model and the feature tree for every step of a long job.
        private void WithoutRedraw(Action work)
        {
            ModelView view = null;
            FeatureManager tree = null;
            try
            {
                view = ActiveSWModel.ActiveView as ModelView;
                if (view != null) view.EnableGraphicsUpdate = false;
                tree = ActiveSWModel.FeatureManager;
                if (tree != null) tree.EnableFeatureTree = false;
            }
            catch (Exception e) { logger.Warn("Redraw could not be switched off: " + e.Message); }
            try { work(); }
            finally
            {
                try { if (tree != null) tree.EnableFeatureTree = true; } catch (Exception e) { logger.Warn("Feature tree: " + e.Message); }
                try { if (view != null) view.EnableGraphicsUpdate = true; ActiveSWModel.GraphicsRedraw2(); }
                catch (Exception e) { logger.Warn("Redraw: " + e.Message); }
            }
        }

        // Replaces the original IMassProperty code. Returns false if MassProperty2 is unusable.
        private bool ComputeInertialPropertiesV2(Link link)
        {
            List<Component2> comps = ComponentsForExport(link);
            logger.Info("Mass properties for link " + link.Name + " (" + comps.Count + " components)");
            link.Inertial.Origin.SetRPY(new double[3] { 0, 0, 0 });
            if (comps.Count == 0)
            {
                link.Inertial.Mass.Value = 0;
                link.Inertial.Origin.SetXYZ(new double[3] { 0, 0, 0 });
                link.Inertial.Inertia.SetMomentMatrix(new double[9]);
                return true;
            }

            MathTransform cs = GetLinkFrameTransform(link);
            if (cs == null) return false;
            double[] comA;
            MassProperty2 mp = Weigh(comps, cs, out comA);
            if (mp == null) return false;
            double mass = mp.Mass;
            if (WeighingLooksWrong(link, mass))
            {
                logger.Warn("Link " + link.Name + " gave " + G(mass * 1000) + " g, weighing it again");
                massTool = null;
                mp = Weigh(comps, cs, out comA);
                if (mp == null) return false;
                mass = mp.Mass;
            }
            double[] com = ToDoubles(mp.CenterOfMass);
            double[] moi = ToDoubles(mp.GetMomentOfInertia((int)swMassPropertyMoment_e.swMassPropertyMomentAboutCenterOfMass));
            if (com == null || moi == null || moi.Length < 9) return false;

            link.Inertial.Mass.Value = mass;
            link.Inertial.Origin.SetXYZ(new[] { com[0], com[1], com[2] });

            // Products-of-inertia sign: rebuild the tensor from principal moments and axes, which has
            // no sign ambiguity, and compare with what GetMomentOfInertia returned.
            double sign = -1;   // original exporter behaviour: SolidWorks returns products, URDF wants the tensor
            try
            {
                double[] pm = ToDoubles(mp.PrincipalMomentsOfInertia);
                double[][] ax = new double[3][];
                for (int k = 0; k < 3; k++) ax[k] = ToDoubles(mp.get_PrincipalAxesOfInertia(k));
                double[,] T = new double[3, 3];
                for (int k = 0; k < 3; k++)
                    for (int i = 0; i < 3; i++)
                        for (int j = 0; j < 3; j++)
                            T[i, j] += pm[k] * ax[k][i] * ax[k][j];
                double tr = Math.Abs(T[0, 0]) + Math.Abs(T[1, 1]) + Math.Abs(T[2, 2]);
                double diag = Math.Abs(T[0, 0] - moi[0]) + Math.Abs(T[1, 1] - moi[4]) + Math.Abs(T[2, 2] - moi[8]);
                double off = Math.Abs(T[0, 1]) + Math.Abs(T[0, 2]) + Math.Abs(T[1, 2]);
                double ePlus = Math.Abs(T[0, 1] - moi[1]) + Math.Abs(T[0, 2] - moi[2]) + Math.Abs(T[1, 2] - moi[5]);
                double eMinus = Math.Abs(T[0, 1] + moi[1]) + Math.Abs(T[0, 2] + moi[2]) + Math.Abs(T[1, 2] + moi[5]);
                if (tr <= 0 || diag > 1e-4 * tr)
                {
                    inertiaUnverified++;
                }
                else if (off < 1e-6 * tr)
                {
                    inertiaNoProducts++;
                }
                else if (ePlus < eMinus)
                {
                    sign = 1; inertiaVerifiedTensor++;
                }
                else
                {
                    sign = -1; inertiaVerifiedProducts++;
                }
            }
            catch (Exception e)
            {
                inertiaUnverified++;
                logger.Warn("Principal axes check failed for " + link.Name + ": " + e.Message);
            }
            link.Inertial.Inertia.Ixx = moi[0];
            link.Inertial.Inertia.Iyy = moi[4];
            link.Inertial.Inertia.Izz = moi[8];
            link.Inertial.Inertia.Ixy = sign * 0.5 * (moi[1] + moi[3]);
            link.Inertial.Inertia.Ixz = sign * 0.5 * (moi[2] + moi[6]);
            link.Inertial.Inertia.Iyz = sign * 0.5 * (moi[5] + moi[7]);

            // Coordinate-system direction self-check: COM in the assembly frame, mapped into the link
            // frame with our own matrix math, must equal what SolidWorks gives with SetCoordinateSystem.
            try
            {
                if (mass > 0)
                {
                    Matrix<double> M = MathOps.GetTransformation(cs);
                    double[] ours = Apply(M.Inverse(), comA);
                    double[] alt = Apply(M, comA);
                    double err = Math.Sqrt(Math.Pow(ours[0] - com[0], 2) + Math.Pow(ours[1] - com[1], 2) + Math.Pow(ours[2] - com[2], 2));
                    double altErr = Math.Sqrt(Math.Pow(alt[0] - com[0], 2) + Math.Pow(alt[1] - com[1], 2) + Math.Pow(alt[2] - com[2], 2));
                    csCheckMaxErr = Math.Max(csCheckMaxErr, err);
                    csCheckMaxAltErr = Math.Max(csCheckMaxAltErr, altErr);
                    csCheckCount++;
                }
            }
            catch (Exception e)
            {
                logger.Warn("CS direction self-check failed for " + link.Name + ": " + e.Message);
            }
            return true;
        }

        #endregion Membership and mass

        #region Geometry for checks

        // Cylinder axes of a leaf part in assembly space: {ox, oy, oz, ax, ay, az, radius}
        private List<double[]> GetCylinders(Component2 leaf)
        {
            List<double[]> result;
            string key = leaf.Name2;
            if (cylinderCache.TryGetValue(key, out result)) return result;
            result = new List<double[]>();
            cylinderCache[key] = result;
            object[] bodies = leaf.GetBodies3((int)swBodyType_e.swSolidBody, out object _) as object[];
            if (bodies == null) return result;

            Matrix<double> T = leaf.Transform2 == null ? DenseMatrix.CreateIdentity(4) : MathOps.GetTransformation(leaf.Transform2);
            bool partSpace = BodiesInPartSpace(leaf, bodies, T);
            foreach (object bo in bodies)
            {
                Body2 body = bo as Body2;
                if (body == null) continue;
                object[] faces = body.GetFaces() as object[];
                if (faces == null) continue;
                foreach (object fo in faces)
                {
                    try
                    {
                        Surface s = ((Face2)fo).GetSurface() as Surface;
                        if (s == null || !s.IsCylinder()) continue;
                        double[] p = ToDoubles(s.CylinderParams);
                        double[] o = { p[0], p[1], p[2] };
                        double[] a = { p[3], p[4], p[5] };
                        if (partSpace)
                        {
                            o = Apply(T, o);
                            a = Rotate(T, a);
                        }
                        a = Unit(a);
                        result.Add(new[] { o[0], o[1], o[2], a[0], a[1], a[2], p[6] });
                    }
                    catch (Exception) { }
                }
            }
            return result;
        }

        // Component bodies may come in part space or assembly space; decide by comparing box centres.
        private static bool BodiesInPartSpace(Component2 c, object[] bodies, Matrix<double> T)
        {
            double[] cb = ToDoubles(c.GetBox(false, false));
            if (cb == null || cb.Length < 6) return true;
            double[] lo = { double.MaxValue, double.MaxValue, double.MaxValue };
            double[] hi = { double.MinValue, double.MinValue, double.MinValue };
            foreach (object bo in bodies)
            {
                double[] b = ToDoubles(((Body2)bo).GetBodyBox());
                if (b == null || b.Length < 6) continue;
                for (int k = 0; k < 3; k++) { lo[k] = Math.Min(lo[k], b[k]); hi[k] = Math.Max(hi[k], b[k + 3]); }
            }
            if (lo[0] == double.MaxValue) return true;
            double[] raw = { (lo[0] + hi[0]) / 2, (lo[1] + hi[1]) / 2, (lo[2] + hi[2]) / 2 };
            double[] xf = Apply(T, raw);
            double[] c0 = { (cb[0] + cb[3]) / 2, (cb[1] + cb[4]) / 2, (cb[2] + cb[5]) / 2 };
            double dRaw = Math.Sqrt(Math.Pow(raw[0] - c0[0], 2) + Math.Pow(raw[1] - c0[1], 2) + Math.Pow(raw[2] - c0[2], 2));
            double dXf = Math.Sqrt(Math.Pow(xf[0] - c0[0], 2) + Math.Pow(xf[1] - c0[1], 2) + Math.Pow(xf[2] - c0[2], 2));
            return dXf <= dRaw;
        }

        // Reference axis as a line in assembly space. Returns false if not found.
        private bool GetRefAxisLine(string axisStr, out double[] point, out double[] dir)
        {
            point = null; dir = null;
            Dictionary<string, string> names = GetComponentRefGeoNames(axisStr);
            ModelDoc2 doc = ActiveSWModel;
            Matrix<double> T = null;
            if (!string.IsNullOrEmpty(names["component"]))
            {
                object[] comps = ((AssemblyDoc)ActiveSWModel).GetComponents(false) as object[];
                foreach (object o in comps ?? new object[0])
                {
                    Component2 c = (Component2)o;
                    if (c.Name2 == names["component"])
                    {
                        doc = c.GetModelDoc2();
                        T = MathOps.GetTransformation(c.Transform2);
                    }
                }
            }
            if (doc == null) return false;
            Feature feat = FindFeature(doc, names["geo"], "RefAxis", "AXIS");
            if (feat == null) return false;
            double[] p = ToDoubles(((RefAxis)feat.GetSpecificFeature2()).GetRefAxisParams());
            if (p == null || p.Length < 6) return false;
            double[] a = { p[0], p[1], p[2] };
            double[] b = { p[3], p[4], p[5] };
            if (T != null) { a = Apply(T, a); b = Apply(T, b); }
            point = a;
            dir = Unit(new[] { b[0] - a[0], b[1] - a[1], b[2] - a[2] });
            return true;
        }

        // Reference points named LOOP_<loop>__<link> in the top-level assembly.
        private Dictionary<string, List<KeyValuePair<string, double[]>>> FindLoopPoints(ProReport report)
        {
            Dictionary<string, List<KeyValuePair<string, double[]>>> loops = new Dictionary<string, List<KeyValuePair<string, double[]>>>();
            Feature f = ActiveSWModel.FirstFeature() as Feature;
            while (f != null)
            {
                if (f.GetTypeName2() == "RefPoint" && f.Name.StartsWith(ProNames.LoopPrefix, StringComparison.Ordinal))
                {
                    string rest = f.Name.Substring(ProNames.LoopPrefix.Length);
                    int k = rest.LastIndexOf(ProNames.LoopSeparator, StringComparison.Ordinal);
                    if (k <= 0)
                    {
                        report?.Add("ERROR", f.Name, "Loop point name must be LOOP_<loop name>__<link name>");
                    }
                    else
                    {
                        try
                        {
                            MathPoint mp = ((RefPoint)f.GetSpecificFeature2()).GetRefPoint();
                            double[] xyz = ToDoubles(mp.ArrayData);
                            string loop = rest.Substring(0, k);
                            string linkName = rest.Substring(k + ProNames.LoopSeparator.Length);
                            if (!loops.ContainsKey(loop)) loops[loop] = new List<KeyValuePair<string, double[]>>();
                            loops[loop].Add(new KeyValuePair<string, double[]>(linkName, new[] { xyz[0], xyz[1], xyz[2] }));
                        }
                        catch (Exception e)
                        {
                            report?.Add("ERROR", f.Name, "Could not read the reference point: " + e.Message);
                        }
                    }
                }
                f = f.GetNextFeature() as Feature;
            }
            return loops;
        }

        public List<ClosedLoopTag> CollectClosedLoops(Link baseLink, ProReport report)
        {
            List<ClosedLoopTag> tags = new List<ClosedLoopTag>();
            Dictionary<string, Link> byName = new Dictionary<string, Link>();
            foreach (Link l in LinkMembership.Flatten(baseLink)) byName[l.Name] = l;
            foreach (KeyValuePair<string, List<KeyValuePair<string, double[]>>> kv in FindLoopPoints(report))
            {
                if (kv.Value.Count != 2)
                {
                    report?.Add("ERROR", "loop " + kv.Key, "Needs exactly 2 reference points (one per link side), found " + kv.Value.Count);
                    continue;
                }
                KeyValuePair<string, double[]> a = kv.Value[0], b = kv.Value[1];
                Link la, lb;
                if (!byName.TryGetValue(a.Key, out la) || !byName.TryGetValue(b.Key, out lb))
                {
                    report?.Add("ERROR", "loop " + kv.Key, "Link \"" + (byName.ContainsKey(a.Key) ? b.Key : a.Key) + "\" does not exist");
                    continue;
                }
                if (la == lb)
                {
                    report?.Add("ERROR", "loop " + kv.Key, "Both points are on the same link " + la.Name);
                    continue;
                }
                Matrix<double> Ma = GetLinkFrame(la), Mb = GetLinkFrame(lb);
                if (Ma == null || Mb == null) continue;
                double len = Math.Sqrt(Math.Pow(a.Value[0] - b.Value[0], 2) + Math.Pow(a.Value[1] - b.Value[1], 2) + Math.Pow(a.Value[2] - b.Value[2], 2));
                ClosedLoopTag t = new ClosedLoopTag
                {
                    Name = kv.Key,
                    Type = len < 1e-6 ? "pin" : "rod",
                    Length = len,
                    LinkA = la.Name,
                    LinkB = lb.Name,
                    PointA = Apply(Ma.Inverse(), a.Value),
                    PointB = Apply(Mb.Inverse(), b.Value)
                };
                tags.Add(t);
                report?.Add("OK", "loop " + kv.Key, t.Type + " between " + la.Name + " and " + lb.Name +
                    (t.Type == "rod" ? ", length " + Mm(len) + " mm" : ""));
            }
            return tags;
        }

        #endregion Geometry for checks

        #region Checks

        public ProReport RunChecks(Link baseLink)
        {
            ProReport rep = new ProReport();
            List<Link> links = LinkMembership.Flatten(baseLink);
            try
            {
                if (membership == null) ComputeMembership(LinkMembership.Flatten(baseLink));
                rep.Findings.AddRange(membership.Findings);
                if (membership.Unassigned.Count > 0)
                {
                    rep.Add("WARN", "parts", membership.Unassigned.Count + " visible part(s) are in no link and will be missing: " +
                        string.Join(", ", membership.Unassigned.Take(25)) + (membership.Unassigned.Count > 25 ? ", ..." : ""));
                }
                else
                {
                    rep.Add("OK", "parts", "Every visible part is in a link");
                }
            }
            catch (Exception e)
            {
                rep.Add("WARN", "parts", "Part membership check failed: " + e.Message);
            }

            // Link.Parent is not always set by the original code, so take parents from the tree
            Dictionary<Link, Link> parentOf = new Dictionary<Link, Link>();
            foreach (Link l in links) foreach (Link c in l.Children) parentOf[c] = l;

            Dictionary<string, Link> jointByName = new Dictionary<string, Link>();
            foreach (Link l in links.Where(x => parentOf.ContainsKey(x) && x.Joint != null))
            {
                if (!string.IsNullOrEmpty(l.Joint.Name)) jointByName[l.Joint.Name] = l;
            }

            double totalMass = 0;
            foreach (Link l in links)
            {
                Link parent;
                parentOf.TryGetValue(l, out parent);
                CheckLink(l, parent, rep, ref totalMass);
                if (parent != null) CheckJoint(l, parent, rep, jointByName);
            }

            // Total mass against SolidWorks
            try
            {
                // Weighed together with the links; only needed here if the links were not weighed
                if (assemblyVisibleMass < 0 && !StartMassTool()) throw new Exception("no mass property object");
                double sw = assemblyVisibleMass;
                double diff = sw > 0 ? Math.Abs(totalMass - sw) / sw : 0;
                string msg = "URDF total " + G(totalMass * 1000) + " g, SolidWorks assembly (visible) " + G(sw * 1000) + " g";
                rep.Add(diff <= 0.001 ? "OK" : "WARN", "total mass", msg + (diff <= 0.001 ? "" : string.Format(CultureInfo.InvariantCulture,
                    " ({0:0.0} % different: parts missing, hidden, double counted, or masses edited)", diff * 100)));
            }
            catch (Exception e)
            {
                rep.Add("WARN", "total mass", "Could not read SolidWorks mass properties: " + e.Message);
            }

            // Closed loops
            try { CollectClosedLoops(baseLink, rep); }
            catch (Exception e) { rep.Add("WARN", "loops", "Closed loop check failed: " + e.Message); }

            // Conventions
            if (inertiaVerifiedTensor + inertiaVerifiedProducts + inertiaNoProducts + inertiaUnverified > 0)
            {
                rep.Notes.Add(string.Format("Inertia products: {0} links verified as SolidWorks-products (negated), {1} as tensor (kept), " +
                    "{2} without products, {3} unverified (original rule used).", inertiaVerifiedProducts, inertiaVerifiedTensor, inertiaNoProducts, inertiaUnverified));
                if (inertiaVerifiedProducts > 0 && inertiaVerifiedTensor > 0)
                {
                    rep.Add("WARN", "inertia", "SolidWorks inertia products had different sign conventions on different links. Each link was verified separately.");
                }
            }
            if (csCheckCount > 0)
            {
                bool good = csCheckMaxErr < 1e-7;
                rep.Notes.Add("Coordinate-system direction self-check on " + csCheckCount + " links: max COM difference " +
                    Mm(csCheckMaxErr) + " mm (opposite convention would give " + Mm(csCheckMaxAltErr) + " mm).");
                rep.Add(good ? "OK" : "ERROR", "coordinate systems", good
                    ? "Transform direction verified against SolidWorks (" + csCheckCount + " links)"
                    : "SolidWorks and the exporter disagree on the coordinate system direction by " + Mm(csCheckMaxErr) + " mm. Do not trust this export.");
            }
            LastReport = rep;
            return rep;
        }

        private void CheckLink(Link l, Link parent, ProReport rep, ref double totalMass)
        {
            string cs = l.Joint == null ? null : l.Joint.CoordinateSystemName;
            bool isFixed = parent != null && l.Joint != null && l.Joint.Type == "fixed";
            int ncomp = l.SWComponents == null ? 0 : l.SWComponents.Count;
            double mass = 0;
            try { mass = l.Inertial.Mass.Value; } catch { }
            totalMass += mass;

            if (IsNotSelected(cs) || ProNames.IsAuto(cs))
            {
                rep.Add("ERROR", l.Name, "No coordinate system chosen");
            }
            else if (IsInFlexibleSubassembly(cs))
            {
                rep.Add("ERROR", l.Name, "Coordinate system \"" + cs + "\" is inside a flexible sub-assembly. SolidWorks gives its position " +
                    "in the sub-assembly's own file, not in this pose. Create the coordinate system in the top assembly.");
            }
            else if (cs.StartsWith("Origin_", StringComparison.Ordinal))
            {
                rep.Add("WARN", l.Name, "Uses \"" + cs + "\", which looks auto-generated by an earlier export. It does not follow later model changes. Prefer your own coordinate system at the pivot.");
            }

            if (ncomp == 0)
            {
                if (!isFixed) rep.Add("WARN", l.Name, "No parts picked (empty link: no mesh, no mass)");
            }
            else if (mass <= 0)
            {
                rep.Add("ERROR", l.Name, "Mass is 0. Give the parts a material or a mass override.");
            }
            else
            {
                bool physical = true;
                try
                {
                    Inertia I = l.Inertial.Inertia;
                    Matrix<double> m = DenseMatrix.OfArray(new[,] { { I.Ixx, I.Ixy, I.Ixz }, { I.Ixy, I.Iyy, I.Iyz }, { I.Ixz, I.Iyz, I.Izz } });
                    double[] e = m.Evd().EigenValues.Select(c => c.Real).OrderBy(x => x).ToArray();
                    physical = e[0] > 0 && e[0] + e[1] >= e[2] * (1 - 1e-6);
                }
                catch { }
                double[] com = l.Inertial.Origin.GetXYZ();
                rep.LinkRows.Add(string.Format(CultureInfo.InvariantCulture, "{0}: {1} g, COM ({2}, {3}, {4}), {5} part(s){6}",
                    l.Name, G(mass * 1000), Mm(com[0]), Mm(com[1]), Mm(com[2]), EffectiveLeaves(l).Count,
                    membership != null && membership.HasExclusions.Contains(l) ? ", some parts moved to other links" : ""));
                if (!physical) rep.Add("WARN", l.Name, "Inertia tensor is not physical (check edited values)");
            }
        }

        private void CheckJoint(Link l, Link parentLink, ProReport rep, Dictionary<string, Link> jointByName)
        {
            Joint j = l.Joint;
            string jn = string.IsNullOrEmpty(j.Name) ? l.Name : j.Name;
            string type = j.Type;
            if (type == "revolute" || type == "prismatic")
            {
                double? lo = j.Limit.LowerOrNull, up = j.Limit.UpperOrNull;
                string unit = type == "revolute" ? "rad" : "m";
                if (lo == null || up == null)
                {
                    rep.Add("ERROR", jn, "Lower and upper limits are required for a " + type + " joint");
                }
                else
                {
                    string range = G(lo.Value) + " .. " + G(up.Value) + " " + unit +
                        (type == "revolute" ? " (" + Deg(lo.Value) + " .. " + Deg(up.Value) + " deg)" : "");
                    if (lo.Value > up.Value) rep.Add("ERROR", jn, "Lower limit is above upper limit: " + range);
                    else if (!(lo.Value <= 1e-9 && up.Value >= -1e-9))
                        rep.Add("ERROR", jn, "Limits " + range + " do not include 0. 0 is the export pose. Did you type absolute SolidWorks angles? Use (angle) - (angle in the export pose).");
                    else if (lo.Value == up.Value) rep.Add("WARN", jn, "Lower = upper, the joint cannot move");
                    else rep.Add("OK", jn, "Limits " + range);
                }
                double? ef = j.Limit.EffortOrNull, ve = j.Limit.VelocityOrNull;
                if (ef == null || ef.Value <= 0) rep.Add("WARN", jn, "Effort is 0 or missing");
                if (ve == null || ve.Value <= 0) rep.Add("WARN", jn, "Velocity is 0 or missing");
            }

            // Mimic
            string mj = j.Mimic == null ? null : j.Mimic.JointName;
            if (!string.IsNullOrEmpty(mj))
            {
                Link target;
                if (mj == j.Name) rep.Add("ERROR", jn, "Joint mimics itself");
                else if (!jointByName.TryGetValue(mj, out target)) rep.Add("ERROR", jn, "Mimic joint \"" + mj + "\" does not exist");
                else
                {
                    if (target.Joint.Type == "fixed") rep.Add("ERROR", jn, "Mimics \"" + mj + "\", which is a fixed joint");
                    string tm = target.Joint.Mimic == null ? null : target.Joint.Mimic.JointName;
                    if (!string.IsNullOrEmpty(tm)) rep.Add("WARN", jn, "Mimics \"" + mj + "\", which itself mimics \"" + tm + "\". Many simulators do not support mimic chains.");
                    double? mul = j.Mimic.MultiplierOrNull;
                    if (mul != null && mul.Value == 0) rep.Add("WARN", jn, "Mimic multiplier is 0");
                    if (type == "fixed") rep.Add("ERROR", jn, "A fixed joint cannot mimic");
                    rep.Add("OK", jn, "Mimics " + mj + " x " + G(mul ?? 1) + " + " + G(j.Mimic.OffsetOrNull ?? 0));
                }
            }

            // Geometry: origin, axis, holes
            Matrix<double> M = null;
            try { M = GetLinkFrame(l); } catch { }
            Matrix<double> P = null;
            try { P = GetLinkFrame(parentLink); } catch { }
            double[] axisLocal = j.Axis.GetXYZ();
            if (M != null && P != null)
            {
                Matrix<double> rel = P.Inverse() * M;
                double[] xyz = MathOps.GetXYZ(rel), rpy = MathOps.GetRPY(rel);
                rep.JointRows.Add(string.Format(CultureInfo.InvariantCulture,
                    "{0} [{1}] {2} -> {3}: xyz ({4}, {5}, {6}) rpy ({7}, {8}, {9}) axis ({10}) CS \"{11}\" axis \"{12}\"",
                    jn, type, parentLink.Name, l.Name, Mm(xyz[0]), Mm(xyz[1]), Mm(xyz[2]), Deg(rpy[0]), Deg(rpy[1]), Deg(rpy[2]),
                    axisLocal == null ? "-" : string.Join(" ", axisLocal.Select(G)), j.CoordinateSystemName, j.AxisName));
                // Joint origin written to the URDF must match the coordinate systems (catches values edited by hand)
                double[] wx = j.Origin.GetXYZ(), wr = j.Origin.GetRPY();
                if (wx != null && wr != null)
                {
                    Matrix<double> W = MathOps.GetTransformation(wx, wr);
                    double dpos = Math.Sqrt(Math.Pow(W[0, 3] - rel[0, 3], 2) + Math.Pow(W[1, 3] - rel[1, 3], 2) + Math.Pow(W[2, 3] - rel[2, 3], 2));
                    double drot = 0;
                    for (int a = 0; a < 3; a++) for (int b = 0; b < 3; b++) drot = Math.Max(drot, Math.Abs(W[a, b] - rel[a, b]));
                    if (dpos > 1e-6 || drot > 1e-6)
                        rep.Add("WARN", jn, "Joint origin in the form differs from the coordinate systems by " + Mm(dpos) + " mm / ~" +
                            Deg(drot) + " deg (edited by hand, or the model changed since Preview).");
                }
            }
            if (type == "fixed" || M == null) return;
            if (axisLocal == null || Dot(axisLocal, axisLocal) < 1e-12)
            {
                rep.Add("ERROR", jn, "Joint axis is zero. Pick an axis such as \"" + ProNames.DefaultAxis + "\"");
                return;
            }
            double[] o = { M[0, 3], M[1, 3], M[2, 3] };
            double[] ag = Unit(Rotate(M, Unit(axisLocal)));

            // The coordinate system origin should lie on the reference axis. If not, the joint was placed on
            // the axis (GetLinkFrameTransform). Say so, because the coordinate system is probably out of date.
            if (HasRefAxis(l))
            {
                if (IsInFlexibleSubassembly(j.AxisName))
                {
                    rep.Add("ERROR", jn, "Axis \"" + j.AxisName + "\" is inside a flexible sub-assembly. SolidWorks gives its position " +
                        "in the sub-assembly's own file, not in this pose. Create the axis in the top assembly.");
                }
                try
                {
                    double[] lp, ld;
                    MathTransform rawCs = GetCoordinateSystemTransform(j.CoordinateSystemName);
                    if (rawCs != null && GetRefAxisLine(j.AxisName, out lp, out ld))
                    {
                        double[] raw = ToDoubles(rawCs.ArrayData);
                        double d = DistPointLine(new[] { raw[9], raw[10], raw[11] }, lp, ld);
                        if (type != "prismatic" && d > 1e-5)
                        {
                            bool far = d > 10e-3;
                            rep.Add(far ? "ERROR" : "WARN", jn, "\"" + j.CoordinateSystemName + "\" is " + Mm(d) + " mm off the axis \"" + j.AxisName +
                                "\". " + (far ? "Did you pick the axis of another joint? " : "") +
                                "The joint, mesh and mass were placed on the axis, so the URDF turns about your axis. " +
                                "The point under this coordinate system is probably out of date in SolidWorks.");
                        }
                    }
                }
                catch (Exception e) { logger.Warn("Axis line check failed for " + jn + ": " + e.Message); }
            }
            if (j.ReverseAxis) rep.Add("INFO", jn, "Direction reversed by you");

            if (type == "prismatic") return;

            // Pin / hole check
            double best = double.MaxValue, bestAng = 0, bestR = 0; string bestPart = "";
            HashSet<Link> sidesOnAxis = new HashSet<Link>();
            double nearTilt = double.MaxValue, nearTiltAng = 0;
            foreach (Link side in new[] { parentLink, l })
            {
                foreach (Component2 leaf in EffectiveLeaves(side))
                {
                    List<double[]> cyls;
                    try { cyls = GetCylinders(leaf); } catch { continue; }
                    foreach (double[] c in cyls)
                    {
                        double[] ca = { c[3], c[4], c[5] };
                        double ang = Math.Acos(Math.Min(1, Math.Abs(Dot(ca, ag))));
                        double d = DistPointLine(o, new[] { c[0], c[1], c[2] }, ca);
                        if (d <= 0.05e-3 && ang <= 0.1 * Math.PI / 180) sidesOnAxis.Add(side);
                        if (ang <= 1.0 * Math.PI / 180 && d < best) { best = d; bestAng = ang; bestR = c[6]; bestPart = leaf.Name2; }
                        if (d < 0.05e-3 && ang > 1.0 * Math.PI / 180 && ang < 20 * Math.PI / 180 && d < nearTilt) { nearTilt = d; nearTiltAng = ang; }
                    }
                }
            }
            string hole = best < double.MaxValue ? "dia " + Mm(2 * bestR) + " mm in " + bestPart : "";
            if (best <= 0.05e-3 && bestAng <= 0.1 * Math.PI / 180)
                rep.Add("OK", jn, "On the hole/pin axis (" + hole + "): " + Mm(best) + " mm, " + Deg(bestAng) + " deg" +
                    (sidesOnAxis.Count == 2 ? ", hole found in both links" : ", hole found in one link only"));
            else if (best <= 0.05e-3)
                rep.Add("ERROR", jn, "Axis is tilted " + Deg(bestAng) + " deg against the hole/pin (" + hole + ")");
            else if (best <= 2e-3)
                rep.Add("ERROR", jn, "Origin is " + Mm(best) + " mm off the nearest parallel hole/pin axis (" + hole + "). Likely a shifted joint.");
            else if (nearTilt < double.MaxValue)
                rep.Add("ERROR", jn, "A hole/pin passes through the origin but is tilted " + Deg(nearTiltAng) + " deg against the joint axis. Wrong axis?");
            else
                rep.Add("WARN", jn, "No hole or pin found on this joint axis in links " + parentLink.Name + " / " + l.Name + ". Check the axis by eye.");
        }

        #endregion Checks
    }
}
