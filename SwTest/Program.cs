// Test tool for SW2URDF Pro. Drives a real SolidWorks from outside.
// Usage: swtest.exe <assembly.SLDASM> <output folder> <mode> [path to SW2URDF_Pro.dll]
//   inproc          run the add-in inside SolidWorks (main thread): build links + checks
//   "inproc export" same, plus meshes and URDF into <output folder>/inproc_pkg
//   full            same logic from this process (slower): build links + checks
//   "full export"   same, plus meshes and URDF (add "testlimits" to fill in joint limits, "fine" for fine meshes)
//   probe           step-by-step API probe, to find a call that crashes SolidWorks
//   "full pages"    goes Next / Previous / Next through the export pages and checks that no link or joint changes
//                   (add "fakemass" to skip the mass step)
//   "full form"     drives the two export pages (reverse, axis change, bulk edit, mimic off, save + load)
//   add "own" to any mode ("own full export", ...): start a separate SolidWorks for the test and close
//                   it at the end, so a SolidWorks session that is already open is not touched
//   exit            close SolidWorks if only this assembly is open read-only
// The assembly is opened read-only and never saved. It needs a saved link tree.
using SolidWorks.Interop.sldworks;
using SolidWorks.Interop.swconst;
using SW2URDF.URDF;
using SW2URDF.URDFExport;
using System;
using System.Collections.Generic;
using System.IO;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Threading;

static class P
{
    static void Log(string s) { Console.WriteLine(DateTime.Now.ToString("HH:mm:ss.fff ") + s); Console.Out.Flush(); }
    static string D(object o)
    {
        Array a = o as Array; if (a == null) return o == null ? "null" : o.ToString();
        return "[" + string.Join(", ", a.Cast<object>().Select(x => Convert.ToDouble(x).ToString("G6"))) + "]";
    }

    [DllImport("ole32.dll")] static extern int GetRunningObjectTable(int reserved, out IRunningObjectTable rot);
    [DllImport("ole32.dll")] static extern int CreateBindCtx(int reserved, out IBindCtx ctx);

    delegate bool EnumProc(IntPtr h, IntPtr l);
    [DllImport("user32.dll")] static extern bool EnumWindows(EnumProc e, IntPtr l);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr h, System.Text.StringBuilder s, int n);
    [DllImport("user32.dll")] static extern bool PostMessage(IntPtr h, uint m, IntPtr w, IntPtr l);

    // A second session shows "A journal file could not be created" at startup. Press OK in our own process only.
    static void CloseStartupDialog()
    {
        EnumWindows((h, l) =>
        {
            uint pid; GetWindowThreadProcessId(h, out pid);
            System.Text.StringBuilder c = new System.Text.StringBuilder(64); GetClassName(h, c, 64);
            if (pid == own.Id && IsWindowVisible(h) && c.ToString() == "#32770") PostMessage(h, 0x111, (IntPtr)2, IntPtr.Zero);
            return true;
        }, IntPtr.Zero);
    }

    // SolidWorks registers every session as "SolidWorks_PID_<pid>"
    static object FromRot(string name)
    {
        IRunningObjectTable rot; IBindCtx ctx; IEnumMoniker en;
        GetRunningObjectTable(0, out rot); CreateBindCtx(0, out ctx);
        rot.EnumRunning(out en);
        IMoniker[] m = new IMoniker[1];
        while (en.Next(1, m, IntPtr.Zero) == 0)
        {
            string s; m[0].GetDisplayName(ctx, null, out s);
            object o;
            if (s == name && rot.GetObject(m[0], out o) == 0) return o;
        }
        return null;
    }

    static Process own;

    static SldWorks StartOwn()
    {
        own = Process.Start(@"C:\Program Files\SOLIDWORKS Corp\SOLIDWORKS\SLDWORKS.exe");
        Log("started own SolidWorks, pid " + own.Id);
        for (int i = 0; i < 300; i++)
        {
            Thread.Sleep(1000);
            if (own.HasExited) throw new Exception("the test SolidWorks exited");
            CloseStartupDialog();
            SldWorks sw = FromRot("SolidWorks_PID_" + own.Id) as SldWorks;
            if (sw != null)
            {
                try { if (sw.StartupProcessCompleted) return sw; } catch (COMException) { }
            }
        }
        throw new Exception("the test SolidWorks did not become ready");
    }

    [STAThread]
    static int Main(string[] args)
    {
        try { return Run(args); }
        finally
        {
            if (own != null && !own.HasExited)
            {
                try { ((SldWorks)FromRot("SolidWorks_PID_" + own.Id)).CloseAllDocuments(true); } catch (Exception) { }
                try { ((SldWorks)FromRot("SolidWorks_PID_" + own.Id)).ExitApp(); } catch (Exception) { }
                if (!own.WaitForExit(30000)) own.Kill();   // only the process started here
                Log("own SolidWorks closed");
            }
        }
    }

    const System.Reflection.BindingFlags BF = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Static |
        System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic;
    static T Fld<T>(object o, string n) { return (T)o.GetType().GetField(n, BF).GetValue(o); }
    static void Call(object o, string n, params object[] a) { o.GetType().GetMethod(n, BF).Invoke(o, a); System.Windows.Forms.Application.DoEvents(); }
    static bool allOk = true;
    static void Check(string what, bool ok) { Log((ok ? "PASS " : "FAIL ") + what); allOk &= ok; }

    static int TestForm(SldWorks sw, ModelDoc2 doc, LinkNode baseNode, ExportHelper helper)
    {
        var form = new SW2URDF.UI.AssemblyExportForm(sw, baseNode, helper);
        form.Show(); System.Windows.Forms.Application.DoEvents();
        var jt = Fld<System.Windows.Forms.TreeView>(form, "treeViewJointTree");
        var lt = Fld<System.Windows.Forms.TreeView>(form, "treeViewLinkProperties");
        LinkNode n = (LinkNode)jt.Nodes[0];
        Joint j = n.Link.Joint;
        jt.SelectedNode = n; System.Windows.Forms.Application.DoEvents();
        string axisName = j.AxisName, csName = j.CoordinateSystemName;
        double[] a0 = j.Axis.GetXYZ(); double m0 = n.Link.Inertial.Mass.Value;
        double[] o0 = { j.Origin.X, j.Origin.Y, j.Origin.Z };
        Log("joint " + j.Name + " axis " + D(a0) + " from " + axisName + ", " + csName);
        var rev = Fld<System.Windows.Forms.CheckBox>(form, "reverseAxisCheckBox");
        rev.Checked = true; System.Windows.Forms.Application.DoEvents();
        Check("reverse flips the axis: " + D(j.Axis.GetXYZ()), a0.Zip(j.Axis.GetXYZ(), (x, y) => Math.Abs(x + y)).Max() < 1e-12 && j.ReverseAxis);

        var axisBox = Fld<System.Windows.Forms.ComboBox>(form, "comboBoxAxis");
        axisBox.SelectedIndex = axisBox.FindStringExact("CS +Z"); System.Windows.Forms.Application.DoEvents();
        Check("axis CS +Z reversed gives -Z: " + D(j.Axis.GetXYZ()), Math.Abs(j.Axis.Z + 1) < 1e-12);
        axisBox.SelectedIndex = axisBox.FindStringExact(axisName); rev.Checked = false; System.Windows.Forms.Application.DoEvents();
        Check("back to the first axis", a0.Zip(j.Axis.GetXYZ(), (x, y) => Math.Abs(x - y)).Max() < 1e-12);

        var csBox = Fld<System.Windows.Forms.ComboBox>(form, "comboBoxOrigin");
        csBox.SelectedIndex = csBox.FindStringExact(ProNames.AssemblyOrigin); System.Windows.Forms.Application.DoEvents();
        Log("origin with Assembly Origin: " + D(new[] { j.Origin.X, j.Origin.Y, j.Origin.Z }));
        csBox.SelectedIndex = csBox.FindStringExact(csName); System.Windows.Forms.Application.DoEvents();
        Check("coordinate system back gives the same origin and mass", Math.Abs(j.Origin.X - o0[0]) + Math.Abs(j.Origin.Y - o0[1]) + Math.Abs(j.Origin.Z - o0[2]) < 1e-12 &&
            Math.Abs(n.Link.Inertial.Mass.Value - m0) < 1e-9);

        Fld<System.Windows.Forms.TextBox>(form, "textBoxLimitLower").Text = "0"; Fld<System.Windows.Forms.TextBox>(form, "textBoxLimitUpper").Text = "1.25";
        Fld<System.Windows.Forms.TextBox>(form, "textBoxLimitEffort").Text = "0.5"; Fld<System.Windows.Forms.TextBox>(form, "textBoxLimitVelocity").Text = "2";
        var mimic = Fld<System.Windows.Forms.CheckBox>(form, "MimicCheckBox");
        j.Mimic.Update(j.Name, "1", "0"); Call(form, "FillJointPropertyBoxes", j); 
        Fld<System.Windows.Forms.TextBox>(form, "textBoxLimitUpper").Text = "1.25"; Fld<System.Windows.Forms.TextBox>(form, "textBoxLimitLower").Text = "0";
        Fld<System.Windows.Forms.TextBox>(form, "textBoxLimitEffort").Text = "0.5"; Fld<System.Windows.Forms.TextBox>(form, "textBoxLimitVelocity").Text = "2";
        Check("mimic box ticked", mimic.Checked); mimic.Checked = false;
        Call(form, "TickAll", jt, true); Call(form, "CopyJointValuesToTicked", false);
        List<LinkNode> joints = new List<LinkNode>(); Action<LinkNode> walk = null; walk = x => { joints.Add(x); foreach (LinkNode c in x.Nodes) walk(c); };
        foreach (LinkNode x in jt.Nodes) walk(x);
        Check("limits copied to all " + joints.Count + " joints", joints.Where(x => x.Link.Joint.Type != "fixed").All(x => x.Link.Joint.Limit.UpperOrNull == 1.25));
        Check("mimic removed after unticking", !j.Mimic.ElementContainsData());
        rev.Checked = true; System.Windows.Forms.Application.DoEvents();

        Call(form, "ButtonJointNextClick", null, EventArgs.Empty);
        Call(form, "TickAll", lt, true); Call(form, "SetTickedMeshDetail", true);
        joints.Add(baseNode);
        Check("all links fine", joints.All(x => x.Link.STLQualityFine));
        lt.SelectedNode = baseNode; System.Windows.Forms.Application.DoEvents();
        Fld<System.Windows.Forms.RadioButton>(form, "radioButtonCourse").Checked = true; System.Windows.Forms.Application.DoEvents();
        Check("one link back to coarse", !baseNode.Link.STLQualityFine && joints.Count(x => x.Link.STLQualityFine) == joints.Count - 1);
        lt.SelectedNode = lt.Nodes[0].Nodes[0]; System.Windows.Forms.Application.DoEvents();
        Check("selecting another link keeps its setting", !baseNode.Link.STLQualityFine && joints.Count(x => x.Link.STLQualityFine) == joints.Count - 1);

        // Save and load like the add-in does, without touching the assembly
        string xml = (string)typeof(ConfigurationSerialization).GetMethod("SerializeToString", BF).Invoke(null, new object[] { baseNode });
        Check("saved: mesh detail and reverse", xml.Contains("<STLQualityFine>true") && xml.Contains("<ReverseAxis>true"));
        foreach (var m in typeof(ConfigurationSerialization).GetMethods(BF)) if (m.Name == "DeserializeFromString")
        {
            if (m.GetParameters().Length != 1 || m.GetParameters()[0].ParameterType != typeof(string)) continue;
            LinkNode back = m.Invoke(null, new object[] { xml }) as LinkNode;
            if (back == null) continue;
            LinkNode b1 = (LinkNode)back.Nodes[0];
            Check("loaded (" + m.Name + "): fine and reverse kept", b1.Link.STLQualityFine && !back.Link.STLQualityFine && b1.Link.Joint.ReverseAxis);
            Check("clone keeps fine and reverse", b1.Link.Clone().STLQualityFine && b1.Link.Clone().Joint.ReverseAxis);
        }
        form.GetType().GetField("closeHandled", BF).SetValue(form, true);
        form.Close();
        Log(allOk ? "FORM TEST PASSED" : "FORM TEST FAILED");
        return allOk ? 0 : 4;
    }

    static string Snap(LinkNode n)
    {
        Func<double[], string> f = a => string.Join(" ", a.Select(x => x.ToString("R")));
        Link l = n.Link; Joint j = l.Joint; Inertia I = l.Inertial.Inertia;
        string s = l.Name + "\n  m " + l.Inertial.Mass.Value.ToString("R") + " com " + f(l.Inertial.Origin.GetXYZ()) +
            " I " + f(new[] { I.Ixx, I.Ixy, I.Ixz, I.Iyy, I.Iyz, I.Izz }) + " rgba " + f(l.Visual.Material.Color.GetColor()) + " fine " + l.STLQualityFine;
        if (!n.IsBaseNode) s += "\n  joint " + j.Name + " " + j.Type + " cs " + j.CoordinateSystemName + " axis " + j.AxisName + " o " + f(new[] { j.Origin.X, j.Origin.Y, j.Origin.Z }) +
            " a " + f(j.Axis.GetXYZ()) + " lim " + j.Limit.LowerOrNull + " " + j.Limit.UpperOrNull;
        return s;
    }

    static int TestPages(SldWorks sw, LinkNode baseNode, ExportHelper helper)
    {
        List<LinkNode> all = new List<LinkNode>(); Action<LinkNode> walk = null; walk = x => { all.Add(x); foreach (LinkNode c in x.Nodes) walk(c); };
        walk(baseNode);
        Dictionary<LinkNode, string> before = all.ToDictionary(x => x, x => Snap(x));
        Action<string> same = step =>
        {
            List<LinkNode> bad = all.Where(x => Snap(x) != before[x]).ToList();
            foreach (LinkNode x in bad) Log("CHANGED " + before[x] + "\n  -> " + Snap(x));
            Check(step + ": " + bad.Count + " of " + all.Count + " links changed", bad.Count == 0);
        };
        Action pump = () => System.Windows.Forms.Application.DoEvents();
        var form = new SW2URDF.UI.AssemblyExportForm(sw, baseNode, helper);
        form.Show(); pump(); form.Activate(); pump();
        var jt = Fld<System.Windows.Forms.TreeView>(form, "treeViewJointTree");
        var lt = Fld<System.Windows.Forms.TreeView>(form, "treeViewLinkProperties");
        jt.SelectedNode = jt.Nodes[0]; pump();
        Call(form, "ButtonJointNextClick", null, EventArgs.Empty); pump();
        lt.SelectedNode = baseNode; pump();
        lt.SelectedNode = baseNode.Nodes[0]; pump();
        Call(form, "SaveSelectedNode");
        same("Next, then click two links");
        Call(form, "ButtonLinksPreviousClick", null, EventArgs.Empty); pump();
        jt.SelectedNode = jt.Nodes[jt.Nodes.Count - 1]; pump();
        jt.SelectedNode = jt.Nodes[0]; pump();
        Call(form, "SaveSelectedNode");
        same("Previous, then click two joints");
        Call(form, "ButtonJointNextClick", null, EventArgs.Empty); pump();
        Call(form, "SaveSelectedNode");
        same("Next, then export without clicking a link");
        foreach (LinkNode x in all) { lt.SelectedNode = x; pump(); }
        Call(form, "SaveSelectedNode");
        same("Click every link");
        // An edit must still arrive, in the right link only
        lt.SelectedNode = all[all.Count - 1]; pump();
        Fld<System.Windows.Forms.TextBox>(form, "textBoxMass").Text = "0.123";
        lt.SelectedNode = baseNode; pump();
        Check("typed mass is kept", all[all.Count - 1].Link.Inertial.Mass.Value == 0.123 && all.Count(x => Snap(x) != before[x]) == 1);
        form.GetType().GetField("closeHandled", BF).SetValue(form, true);
        form.Close();
        Log(allOk ? "PAGES TEST PASSED" : "PAGES TEST FAILED");
        return allOk ? 0 : 4;
    }

    static int Run(string[] args)
    {
        string path = args[0], outDir = args[1], mode = args[2];
        try
        {
            Log("connect");
            SldWorks sw = mode.Contains("own") ? StartOwn() : (SldWorks)Activator.CreateInstance(Type.GetTypeFromProgID("SldWorks.Application"));
            sw.Visible = true;
            Log("rev " + sw.RevisionNumber());
            sw.CommandInProgress = true;
            if (mode == "exit")
            {
                sw.CommandInProgress = false;
                object[] docs = sw.GetDocuments() as object[];
                List<string> visible = new List<string>();
                bool safe = true;
                if (docs != null) foreach (object o in docs)
                {
                    ModelDoc2 d = (ModelDoc2)o;
                    if (!d.Visible) continue;
                    visible.Add(d.GetPathName() + (d.IsOpenedReadOnly() ? " [read-only]" : " [editable]"));
                    if (!d.IsOpenedReadOnly() || !string.Equals(d.GetPathName(), path, StringComparison.OrdinalIgnoreCase)) safe = false;
                }
                Log("visible docs: " + string.Join("; ", visible));
                if (!safe) { Log("NOT closing SolidWorks: other documents are open"); return 3; }
                sw.CloseAllDocuments(true);
                sw.ExitApp();
                Log("SolidWorks closed");
                return 0;
            }
            ModelDoc2 doc = (ModelDoc2)sw.ActiveDoc;
            if (doc == null || !string.Equals(doc.GetPathName(), path, StringComparison.OrdinalIgnoreCase))
            {
                int err = 0, warn = 0;
                Log("open read-only " + path);
                doc = sw.OpenDoc6(path, (int)swDocumentTypes_e.swDocASSEMBLY,
                    (int)swOpenDocOptions_e.swOpenDocOptions_Silent | (int)swOpenDocOptions_e.swOpenDocOptions_ReadOnly, "", ref err, ref warn);
                Log("opened err=" + err + " warn=" + warn + " null=" + (doc == null));
            }
            AssemblyDoc assy = (AssemblyDoc)doc;
            Log("resolve " + assy.ResolveAllLightWeightComponents(false));

            if (mode.Contains("inproc"))
            {
                sw.CommandInProgress = false;
                Log("I GetAddInObject");
                dynamic addin = sw.GetAddInObject("{3d1f0a52-8c4e-4b7a-a6d2-5e9b0c7f1a24}");
                if (addin == null)
                {
                    Log("I not loaded; LoadAddIn -> " + sw.LoadAddIn(args[3]));
                    addin = sw.GetAddInObject("{3d1f0a52-8c4e-4b7a-a6d2-5e9b0c7f1a24}");
                    if (addin == null) addin = sw.GetAddInObject("SW2URDF.SW.SwAddin");
                }
                else
                {
                    Log("I add-in was already loaded by SolidWorks at startup");
                }
                Log("I addin null=" + (addin == null));
                string dir = mode.Contains("export") ? outDir : "";
                Log("I HeadlessExport dir='" + dir + "'");
                string rep = addin.HeadlessExport(dir, "inproc_pkg", true);
                Log("I returned");
                Console.WriteLine(rep);
                Log("DONE");
                return 0;
            }

            Log("load config");
            bool error;
            LinkNode baseNode = ConfigurationSerialization.LoadBaseNodeFromModel(doc, out error);
            Log("config error=" + error + " null=" + (baseNode == null));
            List<string> problems = new List<string>();
            CommonSwOperations.LoadSWComponents(doc, baseNode, problems);
            Log("problem links: " + string.Join(",", problems));

            if (mode.Contains("probe"))
            {
                Log("P1 GetComponents(false)");
                object[] all = assy.GetComponents(false) as object[];
                Log("P1 count " + (all == null ? -1 : all.Length));
                foreach (object o in all)
                {
                    Component2 c = (Component2)o;
                    Log("  Name2"); string n = c.Name2;
                    Log("  " + n + " IsSuppressed"); bool s = c.IsSuppressed();
                    Log("  GetChildren"); object[] kids = c.GetChildren() as object[];
                    Log("  GetParent"); Component2 par = c.GetParent();
                    Log("  IsHidden"); bool h = c.IsHidden(true);
                    Log("  IsEnvelope"); bool e = c.IsEnvelope();
                    Log("  -> supp=" + s + " kids=" + (kids == null ? 0 : kids.Length) + " parent=" + (par == null ? "-" : par.Name2) + " hidden=" + h + " env=" + e);
                }

                object linkObj = baseNode.Link;
                System.Reflection.MemberInfo mi = linkObj.GetType().GetMember("SWComponents")[0];
                object listObj = mi is System.Reflection.FieldInfo ? ((System.Reflection.FieldInfo)mi).GetValue(linkObj) : ((System.Reflection.PropertyInfo)mi).GetValue(linkObj, null);
                List<Component2> comps = ((System.Collections.IEnumerable)listObj).Cast<Component2>().ToList();
                Log("P3 base link comps: " + string.Join(", ", comps.Select(c => c.Name2)));
                string csName = baseNode.Link.Joint.CoordinateSystemName;
                Log("P3 GetCoordinateSystemTransformByName " + csName);
                MathTransform cs = doc.Extension.GetCoordinateSystemTransformByName(csName);
                Log("P3 cs null=" + (cs == null) + (cs == null ? "" : " " + D(cs.ArrayData)));
                Log("P3 CreateMassProperty2");
                MassProperty2 mp = (MassProperty2)doc.Extension.CreateMassProperty2();
                Log("P3 UseSystemUnits"); mp.UseSystemUnits = true;
                Log("P3 IncludeHidden"); mp.IncludeHiddenBodiesOrComponents = true;
                Log("P3 SelectedItems"); mp.SelectedItems = comps.Cast<object>().ToArray();
                Log("P3 Mass (before cs)"); Log("   " + mp.Mass);
                Log("P3 CenterOfMass"); Log("   " + D(mp.CenterOfMass));
                Log("P3 GetMomentOfInertia"); Log("   " + D(mp.GetMomentOfInertia((int)swMassPropertyMoment_e.swMassPropertyMomentAboutCenterOfMass)));
                Log("P3 PrincipalMoments"); Log("   " + D(mp.PrincipalMomentsOfInertia));
                for (int k = 0; k < 3; k++) { Log("P3 PrincipalAxes " + k); Log("   " + D(mp.get_PrincipalAxesOfInertia(k))); }
                if (mode.Contains("cs"))
                {
                    Log("P3 SetCoordinateSystem"); Log("   " + mp.SetCoordinateSystem(cs));
                    Log("P3 Recalculate"); Log("   " + mp.Recalculate());
                    Log("P3 Mass"); Log("   " + mp.Mass);
                    Log("P3 CenterOfMass"); Log("   " + D(mp.CenterOfMass));
                    Log("P3 GetMomentOfInertia"); Log("   " + D(mp.GetMomentOfInertia((int)swMassPropertyMoment_e.swMassPropertyMomentAboutCenterOfMass)));
                    Log("P3 PrincipalMoments"); Log("   " + D(mp.PrincipalMomentsOfInertia));
                    for (int k = 0; k < 3; k++) { Log("P3 PrincipalAxes " + k); Log("   " + D(mp.get_PrincipalAxesOfInertia(k))); }
                }
            }

            if (mode.Contains("full"))
            {
                Log("F new ExportHelper");
                ExportHelper helper = new ExportHelper(sw);
                if (mode.Contains("fakemass")) helper.SetComputeInertial(false);
                Log("F CreateRobotFromTreeView");
                bool ok = helper.CreateRobotFromTreeView(baseNode);
                Log("F created=" + ok);
                Check("SolidWorks draws again", ((ModelView)doc.ActiveView).EnableGraphicsUpdate && doc.FeatureManager.EnableFeatureTree);
                if (!ok) return 2;
                if (mode.Contains("fakemass"))
                {
                    int k = 0; Action<LinkNode> w = null;
                    w = x =>
                    {
                        k++; Link l = x.Link;
                        l.Inertial.Mass.Value = k + 1.0 / 3; l.Inertial.Origin.SetXYZ(new[] { k + 1.0 / 7, k + 2.0 / 7, k + 3.0 / 7 });
                        l.Inertial.Inertia.SetMomentMatrix(new[] { k + 1.0 / 9, 0.01, 0.02, 0.01, k + 2.0 / 9, 0.03, 0.02, 0.03, k + 4.0 / 9 });
                        foreach (LinkNode c in x.Nodes) w(c);
                    };
                    w(baseNode);
                    return TestPages(sw, baseNode, helper);
                }
                Log("F RunChecks");
                ProReport rep = helper.RunChecks(helper.URDFRobot.BaseLink);
                Log("F checks: " + rep.Summary());
                Console.WriteLine(rep.ToText(path, null));
                if (mode.Contains("snap")) { Action<LinkNode> w = null; w = x => { Console.WriteLine("SNAP " + Snap(x)); foreach (LinkNode c in x.Nodes) w(c); }; w(baseNode); }
                if (mode.Contains("pages")) return TestPages(sw, baseNode, helper);
                if (mode.Contains("form")) return TestForm(sw, doc, baseNode, helper);
                if (mode.Contains("export"))
                {
                    Stack<Link> st = new Stack<Link>(); st.Push(helper.URDFRobot.BaseLink);
                    while (st.Count > 0)
                    {
                        Link l = st.Pop();
                        foreach (Link ch in l.Children) st.Push(ch);
                        if (l.Joint != null && l.Joint.Limit != null && l != helper.URDFRobot.BaseLink)
                        if (mode.Contains("testlimits")) { l.Joint.Limit.Lower = -0.5; l.Joint.Limit.Upper = 1.2; l.Joint.Limit.Effort = 1; l.Joint.Limit.Velocity = 2; }
                        object listObj = helper.GetType().GetMethod("ComponentsForExport").Invoke(helper, new object[] { l });
                        List<Component2> cs2 = ((System.Collections.IEnumerable)listObj).Cast<Component2>().ToList();
                        double[] bb = null;
                        foreach (Component2 c in cs2)
                        {
                            double[] b = (double[])c.GetBox(false, false);
                            if (b == null) continue;
                            if (bb == null) bb = (double[])b.Clone();
                            else for (int i = 0; i < 3; i++) { bb[i] = Math.Min(bb[i], b[i]); bb[i + 3] = Math.Max(bb[i + 3], b[i + 3]); }
                        }
                        MathTransform t = helper.GetLinkFrameTransform(l);
                        double[] td = (double[])t.ArrayData;
                        MassProperty2 mpv = (MassProperty2)doc.Extension.CreateMassProperty2();
                        mpv.UseSystemUnits = true; mpv.IncludeHiddenBodiesOrComponents = true;
                        mpv.SelectedItems = cs2.Select(c => new System.Runtime.InteropServices.DispatchWrapper(c)).ToArray();
                        mpv.Recalculate();
                        Log("LINKINFO " + l.Name + " comps=" + string.Join("|", cs2.Select(c => c.Name2)) + " volume_m3=" + mpv.Volume.ToString("R") +
                            " boxAsm=" + D(bb) + " csOrigin=[" + td[9].ToString("R") + ", " + td[10].ToString("R") + ", " + td[11].ToString("R") + "] csRot=" + D(td.Take(9).ToArray()));
                    }
                    if (mode.Contains("fine"))
                    {
                        st.Push(helper.URDFRobot.BaseLink);
                        while (st.Count > 0) { Link l = st.Pop(); l.STLQualityFine = true; foreach (Link ch in l.Children) st.Push(ch); }
                    }
                    helper.SavePath = outDir;
                    helper.PackageName = "swtest_pkg";
                    Log("F ExportRobot");
                    helper.ExportRobot(true);
                    Check("SolidWorks draws again", ((ModelView)doc.ActiveView).EnableGraphicsUpdate && doc.FeatureManager.EnableFeatureTree);
                    Log("F exported, success=" + helper.LastExportSucceeded + " problems: " + string.Join("; ", helper.ExportProblems));
                }
            }
            sw.CommandInProgress = false;
            Log("DONE");
            return 0;
        }
        catch (Exception e)
        {
            Log("EXCEPTION " + e);
            return 1;
        }
    }
}
