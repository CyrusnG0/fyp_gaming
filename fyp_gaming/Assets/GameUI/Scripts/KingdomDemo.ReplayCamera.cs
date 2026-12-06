// KingdomDemo (partial) - replay camera framing for the showcase cues.
//
// A cue that names an assault ("Before attack") frames the attacking army and the city it is about to strike in the
// map area left of the replay panel, so the battle and the capture are not hidden behind the dock. The camera is
// the TBTK pivot rig: the pivot moves on the ground plane and the camera sits `distance` behind it. The framing only
// moves the camera. Which hexes it frames comes from the viewed seat's own observation (ReplayPlaybackNavigation),
// so it never points at an army or a city that seat's fog hides.

using System.Collections.Generic;
using System.Reflection;
using UnityEngine;
using LuanShi.Engine;

namespace LuanShi
{
    public partial class KingdomDemo : MonoBehaviour
    {
        private const float ReplayFrameMinDistance = 10f;      // keeps some of the surrounding map in view
        private const float ReplayFrameMarginDesign = 24f;     // clear space between the framed hexes and the panels
        private const float ReplayFramePadHexes = 1.5f;        // room for the clash ring, loss numbers and the march

        private bool _replayCameraFramed;
        private static FieldInfo _cameraZoomField;

        /// <summary>Frames the next assault of the loaded recording for the viewed seat. Falls back to the overview when nothing is visible.</summary>
        void FrameReplayUpcomingAssault()
        {
            if (_replaySession == null || obs == null) return;
            List<KeyValuePair<int, int>> hexes = ReplayPlaybackNavigation.UpcomingAssaultHexes(_replaySession, obs);
            var points = new List<Vector3>();
            foreach (KeyValuePair<int, int> h in hexes) points.Add(HexWorld(h.Key, h.Value, 0.5f));
            if (points.Count == 0 || !FrameReplayWorldPoints(points)) ReleaseReplayCameraFrame();
        }

        /// <summary>Puts the camera back on the opening overview, but only if a cue moved it; a presenter's own pan is left alone.</summary>
        void ReleaseReplayCameraFrame()
        {
            if (!_replayCameraFramed) return;
            _replayCameraFramed = false;
            var control = FindAnyObjectByType<TBTK.CameraControl>();
            if (control == null) return;
            Vector3 p = control.transform.position;
            control.transform.position = new Vector3(InitialCameraPivotX, p.y, InitialCameraPivotZ);
            SetReplayCameraDistance(control, Mathf.Clamp(InitialCameraDistance, control.minZoomDistance, control.maxZoomDistance));
        }

        /// <summary>
        /// Snaps the camera so every point (with room around it) lies inside the visible map area, centred in it.
        /// Returns false when there is no camera rig or no room to frame in.
        /// </summary>
        bool FrameReplayWorldPoints(List<Vector3> points)
        {
            var control = FindAnyObjectByType<TBTK.CameraControl>();
            Camera cam = Camera.main;
            if (control == null || cam == null || points == null || points.Count == 0 || Screen.width <= 0) return false;

            // The visible map area, in design units: left of the replay dock, between the top bar and the status strip.
            Rect dock = ReplayPanelArea();
            var area = Rect.MinMaxRect(LeftPanelX + ReplayFrameMarginDesign, PanelTop + ReplayFrameMarginDesign,
                dock.x - ReplayFrameMarginDesign, StatusBarY - ReplayFrameMarginDesign);
            if (area.width < 120f || area.height < 120f) return false;
            float scale = uiViewport.Scale;
            var screenCentre = new Vector2(area.center.x * scale, Screen.height - area.center.y * scale);

            float spacing = Vector3.Distance(HexWorld(0, 0, 0.5f), HexWorld(1, 0, 0.5f));
            float pad = (spacing > 0.1f ? spacing : 1f) * ReplayFramePadHexes;
            var probes = new List<Vector3>();
            Bounds box = new Bounds(points[0], Vector3.zero);
            foreach (Vector3 p in points)
            {
                box.Encapsulate(p);
                foreach (float height in new[] { 0.5f, 1.4f })
                    for (int sx = -1; sx <= 1; sx += 2)
                        for (int sz = -1; sz <= 1; sz += 2)
                            probes.Add(new Vector3(p.x + sx * pad, height, p.z + sz * pad));
            }
            Vector3 centre = box.center;

            float distance = Mathf.Clamp(ReplayFrameMinDistance, control.minZoomDistance, control.maxZoomDistance);
            for (; ; distance += 0.5f)
            {
                SetReplayCameraDistance(control, distance);
                Ray ray = cam.ScreenPointToRay(screenCentre);
                if (new Plane(Vector3.up, new Vector3(0f, centre.y, 0f)).Raycast(ray, out float t))
                {
                    Vector3 hit = ray.GetPoint(t);
                    Vector3 pivot = control.transform.position;
                    control.transform.position = new Vector3(pivot.x + centre.x - hit.x, pivot.y, pivot.z + centre.z - hit.z);
                }
                if (ProbesInside(cam, probes, area, scale) || distance >= control.maxZoomDistance) break;
            }
            _replayCameraFramed = true;
            return true;
        }

        static bool ProbesInside(Camera cam, List<Vector3> probes, Rect area, float scale)
        {
            foreach (Vector3 p in probes)
            {
                Vector3 s = cam.WorldToScreenPoint(p);
                if (s.z <= 0f) return false;
                if (!area.Contains(new Vector2(s.x / scale, (Screen.height - s.y) / scale))) return false;
            }
            return true;
        }

        /// <summary>
        /// Moves the camera to <paramref name="distance"/> behind the pivot. TBTK's CameraControl eases toward its private
        /// zoom target every frame, so that target is set too; otherwise the camera drifts back a moment after the jump.
        /// </summary>
        void SetReplayCameraDistance(TBTK.CameraControl control, float distance)
        {
            Camera cam = Camera.main;
            if (cam == null) return;
            Vector3 local = cam.transform.localPosition;
            cam.transform.localPosition = new Vector3(local.x, local.y, -distance);
            if (_cameraZoomField == null)
                _cameraZoomField = typeof(TBTK.CameraControl).GetField("currentZoom", BindingFlags.Instance | BindingFlags.NonPublic);
            if (_cameraZoomField != null) _cameraZoomField.SetValue(control, -distance);
        }
    }
}
