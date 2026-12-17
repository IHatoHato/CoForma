using UnityEngine;

namespace CoForma.Avatar
{
    /// <summary>
    /// Fallback finger driver for the static ControllerHand_L/R grip (used only when Meta's
    /// controller-driven hand poses are not available). The fitted pose in the prefab is the base;
    /// curls are added on top around each joint's flex axis.
    /// - Index: rests on the trigger at 0, squeezes at 1 (Index Trigger).
    /// - Middle/Ring/Little: relaxed at 0, wrapped at 1 (Hand Trigger).
    /// - Thumb: on the top face while touching a capacitive surface, slightly lifted otherwise.
    /// </summary>
    [DefaultExecutionOrder(200)]
    public class AvatarControllerHandPoser : MonoBehaviour
    {
        [Tooltip("Root of the fitted hand (the 'Hand' child of ControllerHand_L/R). Found by name when empty.")]
        [SerializeField] private Transform _handRoot;
        [Tooltip("Controller coordinate frame (its +Y is the top face). Defaults to this transform.")]
        [SerializeField] private Transform _controllerRoot;

        [Header("Index finger (Index Trigger), degrees at the proximal joint")]
        [Tooltip("Measured in the editor: at +4° the distal finger pad touches the trigger surface (~0.2 cm).")]
        [SerializeField] private float _indexRestCurl = 4f;
        [SerializeField] private float _indexPressedCurl = 22f;

        [Header("Middle / Ring / Little (Hand Trigger), degrees at the proximal joint")]
        [SerializeField] private float _gripReleasedCurl = -25f;
        [SerializeField] private float _gripPressedCurl = 4f;

        [Header("Thumb")]
        [Tooltip("Degrees the thumb lifts toward the controller's +Y when not touching anything.")]
        [SerializeField] private float _thumbLift = 14f;

        [Header("Smoothing")]
        [SerializeField] private float _response = 20f;

        // Share of the curl per joint: proximal, intermediate, distal.
        private static readonly float[] CurlWeights = { 1f, 0.8f, 0.55f };
        private static readonly string[] CurlFingers = { "Index", "Middle", "Ring", "Little" };
        private static readonly string[] CurlJoints = { "Proximal", "Intermediate", "Distal" };

        private struct Joint
        {
            public Transform T;
            public Quaternion Base;
            public Vector3 Axis;   // local, already sign-corrected so +angle = flex / lift
            public float Weight;
        }

        private Joint[][] _fingers;   // [0]=index, [1..3]=middle/ring/little
        private Joint[] _thumb;

        private float _targetTrigger, _targetGrip, _targetThumb;
        private float _trigger, _grip, _thumbTouch = 1f;
        private bool _ready;

        public void SetInputs(float trigger, float grip, bool thumbTouching)
        {
            _targetTrigger = Mathf.Clamp01(trigger);
            _targetGrip = Mathf.Clamp01(grip);
            _targetThumb = thumbTouching ? 1f : 0f;
        }

        private void Awake()
        {
            if (_controllerRoot == null) _controllerRoot = transform;
            if (_handRoot == null) _handRoot = FindDescendant(transform, "Hand");
            if (_handRoot == null)
            {
                Debug.LogWarning($"{name}: no 'Hand' found for {nameof(AvatarControllerHandPoser)}.", this);
                return;
            }

            Transform palm = FindDescendant(_handRoot, "XRHand_Palm");
            Vector3 palmNormal = palm != null ? -palm.up : -_handRoot.up;   // OpenXR palm: +Y is the back of the hand

            _fingers = new Joint[CurlFingers.Length][];
            for (int f = 0; f < CurlFingers.Length; f++)
            {
                _fingers[f] = new Joint[CurlJoints.Length];
                Transform tip = FindDescendant(_handRoot, "XRHand_" + CurlFingers[f] + "Tip");
                for (int j = 0; j < CurlJoints.Length; j++)
                {
                    Transform t = FindDescendant(_handRoot, "XRHand_" + CurlFingers[f] + CurlJoints[j]);
                    _fingers[f][j] = MakeJoint(t, Vector3.right, CurlWeights[j],
                        tip, tipDelta => Vector3.Dot(tipDelta, palmNormal));
                }
            }

            Vector3 up = _controllerRoot.up;
            Transform thumbTip = FindDescendant(_handRoot, "XRHand_ThumbTip");
            Transform thumbMeta = FindDescendant(_handRoot, "XRHand_ThumbMetacarpal");
            Transform thumbProx = FindDescendant(_handRoot, "XRHand_ThumbProximal");
            _thumb = new[]
            {
                MakeLiftJoint(thumbMeta, thumbProx, up, 0.35f, thumbTip),
                MakeLiftJoint(thumbProx, FindDescendant(_handRoot, "XRHand_ThumbDistal"), up, 0.65f, thumbTip),
            };

            _ready = true;
        }

        /// <summary>Builds a joint whose positive rotation moves <paramref name="tip"/> in the direction scored by <paramref name="score"/>.</summary>
        private static Joint MakeJoint(Transform t, Vector3 localAxis, float weight, Transform tip,
            System.Func<Vector3, float> score)
        {
            var joint = new Joint { T = t, Weight = weight, Axis = localAxis };
            if (t == null) return joint;
            joint.Base = t.localRotation;

            if (tip != null)
            {
                Vector3 before = tip.position;
                t.localRotation = joint.Base * Quaternion.AngleAxis(5f, localAxis);
                Vector3 delta = tip.position - before;
                t.localRotation = joint.Base;
                if (score(delta) < 0f) joint.Axis = -localAxis;
            }
            return joint;
        }

        private static Joint MakeLiftJoint(Transform t, Transform child, Vector3 worldUp, float weight, Transform tip)
        {
            if (t == null || child == null) return new Joint { T = null };
            Vector3 boneDir = (child.position - t.position).normalized;
            Vector3 worldAxis = Vector3.Cross(boneDir, worldUp);
            if (worldAxis.sqrMagnitude < 1e-6f) worldAxis = t.right;
            Vector3 localAxis = Quaternion.Inverse(t.rotation) * worldAxis.normalized;
            return MakeJoint(t, localAxis, weight, tip, tipDelta => Vector3.Dot(tipDelta, worldUp));
        }

        private void OnEnable()
        {
            // Snap to the current target so the hand doesn't sweep in when it appears.
            _trigger = _targetTrigger;
            _grip = _targetGrip;
            _thumbTouch = _targetThumb;
        }

        private void LateUpdate()
        {
            if (!_ready || _handRoot == null || !_handRoot.gameObject.activeInHierarchy) return;

            float k = 1f - Mathf.Exp(-_response * Time.deltaTime);
            _trigger = Mathf.Lerp(_trigger, _targetTrigger, k);
            _grip = Mathf.Lerp(_grip, _targetGrip, k);
            _thumbTouch = Mathf.Lerp(_thumbTouch, _targetThumb, k);

            Apply(_fingers[0], Mathf.Lerp(_indexRestCurl, _indexPressedCurl, _trigger));
            float gripCurl = Mathf.Lerp(_gripReleasedCurl, _gripPressedCurl, _grip);
            for (int f = 1; f < _fingers.Length; f++) Apply(_fingers[f], gripCurl);
            Apply(_thumb, (1f - _thumbTouch) * _thumbLift);
        }

        private static void Apply(Joint[] joints, float angle)
        {
            for (int i = 0; i < joints.Length; i++)
            {
                Joint j = joints[i];
                if (j.T == null) continue;
                j.T.localRotation = j.Base * Quaternion.AngleAxis(angle * j.Weight, j.Axis);
            }
        }

        /// <summary>Restores the fitted base pose (editor/debug helper).</summary>
        public void ResetToBasePose()
        {
            if (!_ready) return;
            foreach (var finger in _fingers) Apply(finger, 0f);
            Apply(_thumb, 0f);
        }

        private static Transform FindDescendant(Transform root, string name)
        {
            foreach (Transform child in root)
            {
                if (child.name == name) return child;
                Transform found = FindDescendant(child, name);
                if (found != null) return found;
            }
            return null;
        }
    }
}
