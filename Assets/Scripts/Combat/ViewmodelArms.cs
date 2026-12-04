using UnityEngine;

namespace MyFPS.Weapons
{
    /// <summary>
    /// First-person arms driven by a two-bone IK solve towards grip points on the weapon.
    /// The arms mesh has no Animator: every frame the arm bones go back to their rest pose,
    /// then each hand is solved onto its grip. Since the grips are children of the animated
    /// weapon model, the hands follow recoil / reload / ADS for free.
    /// Runs in edit mode too, so the grips can be adjusted while looking at the hands.
    /// With "Use IK" off, nothing is solved: the arms keep whatever pose was set by hand
    /// in the editor (rotate the bones directly), and follow the gun as its children.
    /// Set up with Tools > Combat > Player Arms.
    /// </summary>
    [ExecuteAlways]
    [DefaultExecutionOrder(1000)]   // after weapon anims, sway and ADS have moved the gun this frame
    public class ViewmodelArms : MonoBehaviour
    {
        [System.Serializable]
        public class Arm
        {
            public Transform upper;     // mixamorig:XArm
            public Transform lower;     // mixamorig:XForeArm
            public Transform hand;      // mixamorig:XHand
            public Transform grip;      // target on the weapon: position = wrist, rotation = hand
            [Tooltip("Direction the elbow points to, in this object's local space (x = right, y = up, z = forward).")]
            public Vector3 elbowHint = new Vector3(0.4f, -1f, -0.2f);
            [Range(0f, 1f)] public float weight = 1f;

            // Rest pose, written by the setup tool from the freshly imported model.
            // Stored rather than read at runtime so edit-mode solving never drifts.
            [HideInInspector] public Quaternion upperRest = Quaternion.identity;
            [HideInInspector] public Quaternion lowerRest = Quaternion.identity;
            [HideInInspector] public Quaternion handRest = Quaternion.identity;
            [HideInInspector] public bool hasRest;

            public bool IsValid => upper != null && lower != null && hand != null;

            public void CaptureRest()
            {
                upperRest = upper.localRotation;
                lowerRest = lower.localRotation;
                handRest = hand.localRotation;
                hasRest = true;
            }

            public void RestoreRest()
            {
                if (!hasRest) return;
                upper.localRotation = upperRest;
                lower.localRotation = lowerRest;
                hand.localRotation = handRest;
            }
        }

        [Tooltip("Off: the arms keep the pose you set by rotating the bones yourself.")]
        [SerializeField] private bool _useIK = true;
        [SerializeField] private Arm _right = new Arm();
        [SerializeField] private Arm _left = new Arm { elbowHint = new Vector3(-0.4f, -1f, -0.2f) };
        [Tooltip("Solve in edit mode so grips can be tweaked visually. Turn off if it gets in the way.")]
        [SerializeField] private bool _previewInEditMode = true;

        public bool UseIK { get => _useIK; set => _useIK = value; }
        public Arm Right => _right;
        public Arm Left => _left;

        private void LateUpdate()
        {
            if (!_useIK) return;
            if (!Application.isPlaying && !_previewInEditMode) return;
            Solve(_right);
            Solve(_left);
        }

        private void OnDisable()
        {
            // Leave the mesh in its rest pose rather than frozen mid-solve
            // (never in manual mode: that would wipe the hand-made pose)
            if (!_useIK) return;
            if (_right.IsValid) _right.RestoreRest();
            if (_left.IsValid) _left.RestoreRest();
        }

        /// <summary>Solve both arms right now (used by the editor to bake a pose).</summary>
        public void SolveNow()
        {
            Solve(_right);
            Solve(_left);
        }

        private void Solve(Arm arm)
        {
            if (!arm.IsValid) return;
            arm.RestoreRest();
            if (arm.grip == null || arm.weight <= 0f) return;

            Vector3 hint = arm.upper.position + transform.TransformDirection(arm.elbowHint);
            SolveTwoBoneIK(arm.upper, arm.lower, arm.hand, arm.grip.position, hint, arm.weight);
            arm.hand.rotation = Quaternion.Slerp(arm.hand.rotation, arm.grip.rotation, arm.weight);
        }

        /// <summary>
        /// Analytic two-bone IK (same approach as Animation Rigging's TwoBoneIK):
        /// bend the middle joint to get the right root-to-tip distance, aim the chain at
        /// the target, then roll it around that axis so the elbow faces the hint.
        /// </summary>
        public static void SolveTwoBoneIK(Transform root, Transform mid, Transform tip,
                                          Vector3 target, Vector3 hint, float weight)
        {
            const float eps = 1e-8f;

            Vector3 a = root.position;
            Vector3 ab = mid.position - a;
            Vector3 bc = tip.position - mid.position;
            Vector3 ac = tip.position - a;
            Vector3 at = Vector3.Lerp(tip.position, target, weight) - a;

            float abLen = ab.magnitude;
            float bcLen = bc.magnitude;
            if (abLen < eps || bcLen < eps) return;

            // 1. Bend the elbow
            float oldAngle = TriangleAngle(ac.magnitude, abLen, bcLen);
            float newAngle = TriangleAngle(at.magnitude, abLen, bcLen);

            Vector3 axis = Vector3.Cross(ab, bc);
            if (axis.sqrMagnitude < eps) axis = Vector3.Cross(hint - a, bc);   // straight arm (rest T-pose)
            if (axis.sqrMagnitude < eps) axis = Vector3.Cross(at, bc);
            if (axis.sqrMagnitude < eps) axis = Vector3.up;
            axis.Normalize();

            mid.rotation = Quaternion.AngleAxis((oldAngle - newAngle) * Mathf.Rad2Deg, axis) * mid.rotation;

            // 2. Aim the chain at the target
            ac = tip.position - a;
            if (ac.sqrMagnitude > eps && at.sqrMagnitude > eps)
                root.rotation = Quaternion.FromToRotation(ac, at) * root.rotation;

            // 3. Roll around the shoulder->hand axis so the elbow points at the hint
            ac = tip.position - a;
            float acLen = ac.magnitude;
            if (acLen < eps) return;
            Vector3 acN = ac / acLen;
            ab = mid.position - a;
            Vector3 ah = hint - a;
            Vector3 abProj = ab - acN * Vector3.Dot(ab, acN);
            Vector3 ahProj = ah - acN * Vector3.Dot(ah, acN);
            float reach = abLen + bcLen;
            if (abProj.sqrMagnitude > reach * reach * 0.001f && ahProj.sqrMagnitude > eps)
                root.rotation = Quaternion.FromToRotation(abProj, ahProj) * root.rotation;
        }

        // Angle at the joint between sides b and c, opposite side a (law of cosines)
        private static float TriangleAngle(float a, float b, float c)
        {
            float cos = Mathf.Clamp((b * b + c * c - a * a) / (2f * b * c), -1f, 1f);
            return Mathf.Acos(cos);
        }

        private void OnDrawGizmosSelected()
        {
            DrawArmGizmos(_right, Color.cyan);
            DrawArmGizmos(_left, Color.yellow);
        }

        private void DrawArmGizmos(Arm arm, Color color)
        {
            if (!arm.IsValid) return;
            Gizmos.color = color;
            if (arm.grip != null) Gizmos.DrawWireSphere(arm.grip.position, 0.015f);
            Gizmos.DrawLine(arm.upper.position, arm.upper.position + transform.TransformDirection(arm.elbowHint) * 0.15f);
        }
    }
}
