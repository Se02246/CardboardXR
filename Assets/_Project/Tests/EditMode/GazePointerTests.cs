using System.Collections.Generic;
using CardboardXR.Interaction;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.UI;

namespace CardboardXR.Stereo.Tests
{
    // The pointer sits at the origin looking down +z.
    public class GazePointerTests
    {
        readonly List<GameObject> m_Created = new();

        [TearDown]
        public void TearDown()
        {
            foreach (var created in m_Created)
            {
                if (created != null)
                    Object.DestroyImmediate(created);
            }
            m_Created.Clear();
        }

        [Test]
        public void Collider_GetsEnterDownUpClickExit()
        {
            var pointer = CreatePointer();
            var cube = CreateCube(new Vector3(0f, 0f, 2f));
            var recorder = cube.AddComponent<PointerEventRecorder>();

            pointer.UpdateGaze();
            Assert.AreSame(cube, pointer.Target);
            Assert.AreEqual(1.5f, pointer.TargetDistance, 1e-4f, "The cube's near face is 1.5 m away.");

            pointer.TriggerDown();
            pointer.TriggerUp();
            MoveTo(cube, new Vector3(0f, 5f, 2f));
            pointer.UpdateGaze();

            Assert.IsNull(pointer.Target);
            Assert.AreEqual("enter down up click exit", recorder.ToString());
        }

        [Test]
        public void LookingAwayBeforeRelease_DoesNotClick()
        {
            var pointer = CreatePointer();
            var cube = CreateCube(new Vector3(0f, 0f, 2f));
            var recorder = cube.AddComponent<PointerEventRecorder>();

            pointer.UpdateGaze();
            pointer.TriggerDown();
            MoveTo(cube, new Vector3(0f, 5f, 2f));
            pointer.UpdateGaze();
            pointer.TriggerUp();

            Assert.AreEqual("enter down exit up", recorder.ToString());
        }

        [Test]
        public void WorldSpaceButton_IsClickedOverItsBackground()
        {
            var pointer = CreatePointer();
            var canvas = CreateWorldCanvas(new Vector3(0f, 0f, 2f));
            CreateGraphic<Image>(canvas, "Background", new Vector2(1000f, 1000f));
            var button = CreateGraphic<Image>(canvas, "Button", new Vector2(200f, 100f)).gameObject.AddComponent<Button>();
            var clicks = 0;
            button.onClick.AddListener(() => clicks++);

            pointer.UpdateGaze();
            Assert.AreSame(button.gameObject, pointer.Target, "The button is drawn over the background.");
            Assert.AreEqual(2f, pointer.TargetDistance, 1e-4f);

            pointer.TriggerDown();
            pointer.TriggerUp();
            Assert.AreEqual(1, clicks);
        }

        [Test]
        public void NearestTargetWins()
        {
            var pointer = CreatePointer();
            CreateCube(new Vector3(0f, 0f, 4f));
            var canvas = CreateWorldCanvas(new Vector3(0f, 0f, 2f));
            var panel = CreateGraphic<Image>(canvas, "Panel", new Vector2(500f, 500f));

            pointer.UpdateGaze();
            Assert.AreSame(panel.gameObject, pointer.Target);

            var nearCube = CreateCube(new Vector3(0f, 0f, 1f));
            pointer.UpdateGaze();
            Assert.AreSame(nearCube, pointer.Target);
        }

        [Test]
        public void RealSurfaces_DoNotHideGraphicsBehindThem()
        {
            const int realSurfaceLayer = 30;
            var pointer = CreatePointer();
            pointer.RealSurfaceMask = 1 << realSurfaceLayer;
            var surface = CreateCube(new Vector3(0f, 0f, 1f));
            surface.layer = realSurfaceLayer;
            var canvas = CreateWorldCanvas(new Vector3(0f, 0f, 2f));
            var panel = CreateGraphic<Image>(canvas, "Panel", new Vector2(500f, 500f));

            pointer.UpdateGaze();
            Assert.AreSame(panel.gameObject, pointer.Target);

            canvas.gameObject.SetActive(false);
            pointer.UpdateGaze();
            Assert.AreSame(surface, pointer.Target, "With nothing behind it, the surface is the target.");
        }

        [Test]
        public void RealSurfaces_HideOnlyUnclickableObjectsBehindThem()
        {
            const int realSurfaceLayer = 30;
            var pointer = CreatePointer();
            pointer.RealSurfaceMask = 1 << realSurfaceLayer;
            var surface = CreateCube(new Vector3(0f, 0f, 1f));
            surface.layer = realSurfaceLayer;
            CreateCube(new Vector3(0f, 0f, 3f));

            pointer.UpdateGaze();
            Assert.AreSame(surface, pointer.Target, "An object that can't be clicked, like a virtual wall, stays hidden.");

            var clickable = CreateCube(new Vector3(0f, 0f, 2f));
            clickable.AddComponent<PointerEventRecorder>();
            pointer.UpdateGaze();
            Assert.AreSame(clickable, pointer.Target);
        }

        // The virtual room's floor lined up with the detected one: whichever is a hair nearer, the
        // real surface is pointed at, every frame, rather than whichever rounding favours.
        [Test]
        public void VirtualSurfaceLevelWithARealOne_LetsTheRealOneWin()
        {
            const int realSurfaceLayer = 30;
            var pointer = CreatePointer();
            pointer.RealSurfaceMask = 1 << realSurfaceLayer;
            var real = CreateCube(new Vector3(0f, 0f, 2f));
            real.layer = realSurfaceLayer;
            var virtualFloor = CreateCube(new Vector3(0f, 0f, 1.99f));

            pointer.UpdateGaze();
            Assert.AreSame(real, pointer.Target, "1 cm nearer is level.");

            MoveTo(virtualFloor, new Vector3(0f, 0f, 2.03f));
            pointer.UpdateGaze();
            Assert.AreSame(real, pointer.Target);

            MoveTo(virtualFloor, new Vector3(0f, 0f, 1.5f));
            pointer.UpdateGaze();
            Assert.AreSame(virtualFloor, pointer.Target, "A virtual surface clearly nearer still hides the real one.");
        }

        [Test]
        public void RayOverride_PointsInsteadOfTheHead()
        {
            var pointer = CreatePointer();
            var ahead = CreateCube(new Vector3(0f, 0f, 2f));
            var aside = CreateCube(new Vector3(3f, 0f, 2f));

            pointer.UpdateGaze();
            Assert.AreSame(ahead, pointer.Target);

            pointer.RayOverride = new Ray(new Vector3(3f, 0f, 0f), Vector3.forward);
            pointer.UpdateGaze();
            Assert.AreSame(aside, pointer.Target);

            pointer.RayOverride = null;
            pointer.UpdateGaze();
            Assert.AreSame(ahead, pointer.Target);
        }

        [Test]
        public void GraphicsOutsideTheRayOrFacingAway_AreMissed()
        {
            var pointer = CreatePointer();
            var canvas = CreateWorldCanvas(new Vector3(0f, 0f, 2f));
            var offToTheSide = CreateGraphic<Image>(canvas, "Off to the side", new Vector2(100f, 100f));
            ((RectTransform)offToTheSide.transform).anchoredPosition = new Vector2(300f, 0f);

            pointer.UpdateGaze();
            Assert.IsNull(pointer.Target);

            var facingAway = CreateWorldCanvas(new Vector3(0f, 0f, 3f));
            facingAway.transform.rotation = Quaternion.Euler(0f, 180f, 0f);
            CreateGraphic<Image>(facingAway, "Facing away", new Vector2(500f, 500f));
            pointer.UpdateGaze();
            Assert.IsNull(pointer.Target);
        }

        GazePointer CreatePointer() => Track(new GameObject("Head")).AddComponent<GazePointer>();

        GameObject CreateCube(Vector3 position)
        {
            var cube = Track(GameObject.CreatePrimitive(PrimitiveType.Cube));
            MoveTo(cube, position);
            return cube;
        }

        [Test]
        public void Reticle_StaysSingleDotAndTurnsCyanWhenInteractive()
        {
            var idle = new Color(1f, 1f, 1f, 0.9f);
            var cyan = new Color(0f, 0.92f, 1f, 0.98f);
            var grab = new Color(1f, 0.72f, 0.22f, 0.98f);

            var resolvedIdle = GazeReticle.ResolveDotColor(false, 0f, idle, cyan, grab);
            Assert.AreEqual(idle.r, resolvedIdle.r, 1e-4f);
            Assert.AreEqual(idle.g, resolvedIdle.g, 1e-4f);
            Assert.AreEqual(idle.b, resolvedIdle.b, 1e-4f);

            var resolvedInteractive = GazeReticle.ResolveDotColor(false, 1f, idle, cyan, grab);
            Assert.Less(resolvedInteractive.r, 0.1f);
            Assert.Greater(resolvedInteractive.g, 0.85f);
            Assert.Greater(resolvedInteractive.b, 0.95f);

            var resolvedGrab = GazeReticle.ResolveDotColor(true, 1f, idle, cyan, grab);
            Assert.AreEqual(grab.r, resolvedGrab.r, 1e-4f);
            Assert.AreEqual(grab.g, resolvedGrab.g, 1e-4f);
            Assert.AreEqual(grab.b, resolvedGrab.b, 1e-4f);

            var shader = Shader.Find("CardboardXR/Reticle");
            if (shader == null)
                return;

            var mat = new Material(shader);
            var go = Track(new GameObject("Test Dot Reticle", typeof(MeshFilter), typeof(MeshRenderer)));
            try
            {
                var renderer = go.GetComponent<MeshRenderer>();
                renderer.sharedMaterial = mat;
                var reticle = go.AddComponent<GazeReticle>();
                var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
                typeof(GazeReticle).GetMethod("Awake", flags)?.Invoke(reticle, null);
                reticle.SetTarget(1.5f, interactive: true);
                typeof(GazeReticle).GetMethod("LateUpdate", flags)?.Invoke(reticle, null);

                Assert.AreEqual(0f, mat.GetFloat("_Inner"), 1e-5f);
            }
            finally
            {
                Object.DestroyImmediate(mat);
            }
        }

        [Test]
        public void MagneticSnap_AttractsRayWithin150PercentZoneToNearestButton()
        {
            var canvas = CreateWorldCanvas(new Vector3(0f, 0f, 2f));
            CreateGraphic<Image>(canvas, "Background", new Vector2(1000f, 1000f));
            var btnA = CreateGraphic<Image>(canvas, "Button A", new Vector2(100f, 60f));
            btnA.gameObject.AddComponent<Button>();
            ((RectTransform)btnA.transform).anchoredPosition = new Vector2(0f, 0f);

            var btnB = CreateGraphic<Image>(canvas, "Button B", new Vector2(100f, 60f));
            btnB.gameObject.AddComponent<Button>();
            ((RectTransform)btnB.transform).anchoredPosition = new Vector2(260f, 0f);

            var gazeCanvas = canvas.GetComponent<GazeCanvas>();
            // Near-miss 65 dp right of Button A center (half-width is 50 dp, 150% limit is 75 dp): snaps to Button A.
            var snapRay = new Ray(new Vector3(0.065f, 0f, 0f), Vector3.forward);
            Assert.IsTrue(gazeCanvas.Raycast(snapRay, 10f, out var hit, out _, out var snapPoint));
            Assert.AreSame(btnA.gameObject, hit.gameObject);
            Assert.IsTrue(snapPoint.HasValue);

            // Farther miss at 130 dp (halfway between A and B, outside 150% cone of both): hits Background instead.
            var midRay = new Ray(new Vector3(0.130f, 0f, 0f), Vector3.forward);
            Assert.IsTrue(gazeCanvas.Raycast(midRay, 10f, out var bgHit, out _, out var bgSnap));
            Assert.AreEqual("Background", bgHit.gameObject.name);
            Assert.IsFalse(bgSnap.HasValue);
        }

        [Test]
        public void MagneticSnap_KeepsReticleCenteredWithoutTeleporting()
        {
            var pointer = CreatePointer();
            var reticleGo = Track(new GameObject("Reticle", typeof(MeshFilter), typeof(MeshRenderer)));
            reticleGo.transform.SetParent(pointer.transform, false);
            var reticle = reticleGo.AddComponent<GazeReticle>();
            var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
            typeof(GazePointer).GetField("m_Reticle", flags)?.SetValue(pointer, reticle);

            var canvas = CreateWorldCanvas(new Vector3(0f, 0f, 2f));
            CreateGraphic<Image>(canvas, "Background", new Vector2(1000f, 1000f));
            var btn = CreateGraphic<Image>(canvas, "Button", new Vector2(100f, 60f));
            btn.gameObject.AddComponent<Button>();

            // Near-miss 65 dp right of button center (inside 150% magnetic halo).
            pointer.transform.position = new Vector3(0.065f, 0f, 0f);
            pointer.UpdateGaze();

            Assert.AreSame(btn.gameObject, pointer.Target);
            Assert.IsTrue(pointer.MagneticSnapWorldPoint.HasValue);
            Assert.Less(Vector3.Angle(Vector3.forward, reticle.LocalDirection), 0.01f);
        }

        [Test]
        public void SmartReticle_FadesInOnlyOnInteractiveTargetsAndDrivesDwellRing()
        {
            Assert.AreEqual(0f, GazeReticle.ComputeTargetVisibility(false, false, 0f, 1.0f), 1e-5f);
            Assert.AreEqual(1f, GazeReticle.ComputeTargetVisibility(false, false, 0f, 10.0f, alwaysVisible: true), 1e-5f);
            Assert.AreEqual(1f, GazeReticle.ComputeTargetVisibility(true, false, 0f, 5.0f), 1e-5f);
            Assert.AreEqual(1f, GazeReticle.ComputeTargetVisibility(false, true, 0f, 5.0f), 1e-5f);
            Assert.AreEqual(1f, GazeReticle.ComputeTargetVisibility(false, false, 0.25f, 5.0f), 1e-5f);
            Assert.AreEqual(0f, GazeReticle.ComputeTargetVisibility(true, true, 0.5f, 0f, alwaysVisible: true, forceHidden: true), 1e-5f);

            var elapsed = 0f;
            GazePointer.StepDwellTimer(true, true, true, false, 0.15f, 1.0f, ref elapsed, out var pEarly, out var clickEarly);
            Assert.AreEqual(0f, pEarly, 1e-5f);
            Assert.IsFalse(clickEarly);

            GazePointer.StepDwellTimer(true, true, true, false, 0.60f, 1.0f, ref elapsed, out var pMid, out var clickMid);
            Assert.Greater(pMid, 0.45f);
            Assert.Less(pMid, 0.60f);
            Assert.IsFalse(clickMid);

            GazePointer.StepDwellTimer(true, true, true, false, 0.60f, 1.0f, ref elapsed, out var pFull, out var clickFull);
            Assert.AreEqual(1f, pFull, 1e-5f);
            Assert.IsTrue(clickFull);

            // Changing target resets dwell timer.
            GazePointer.StepDwellTimer(true, true, false, false, 0.10f, 1.0f, ref elapsed, out var pReset, out _);
            Assert.AreEqual(0f, pReset, 1e-5f);
            Assert.AreEqual(0f, elapsed, 1e-5f);
        }

        static void MoveTo(GameObject target, Vector3 position)
        {
            target.transform.position = position;
            Physics.SyncTransforms();
        }

        // One canvas unit is a millimeter.
        Canvas CreateWorldCanvas(Vector3 position)
        {
            var canvasObject = Track(new GameObject("Canvas", typeof(RectTransform)));
            var canvas = canvasObject.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.WorldSpace;
            canvasObject.AddComponent<GazeCanvas>();
            var rect = (RectTransform)canvasObject.transform;
            rect.sizeDelta = new Vector2(1000f, 1000f);
            rect.localScale = Vector3.one * 0.001f;
            rect.position = position;
            return canvas;
        }

        static T CreateGraphic<T>(Canvas canvas, string name, Vector2 size) where T : Graphic
        {
            var graphicObject = new GameObject(name, typeof(RectTransform));
            graphicObject.transform.SetParent(canvas.transform, false);
            ((RectTransform)graphicObject.transform).sizeDelta = size;
            return graphicObject.AddComponent<T>();
        }

        GameObject Track(GameObject created)
        {
            m_Created.Add(created);
            return created;
        }
    }
}
