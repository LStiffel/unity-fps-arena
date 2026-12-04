using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using MyFPS.Combat;

namespace MyFPS.Level
{
    /// <summary>
    /// Trigger volume that wakes up a group of enemies when the player walks into it (through a door, around a
    /// corner...). Give the enemies Wait For Trigger so the round doesn't wake them first.
    /// Needs trigger colliders on this object (several boxes are fine: a room plus the area in front of its doors);
    /// it sits on Ignore Raycast so shots and the NavMesh never see it.
    /// </summary>
    [RequireComponent(typeof(BoxCollider))]
    public class EnemyTriggerZone : MonoBehaviour
    {
        [SerializeField] private List<Enemy> _enemies = new List<Enemy>();
        [Tooltip("Seconds between the player entering and the enemies turning hostile.")]
        [SerializeField, Min(0f)] private float _delay;
        [Tooltip("Fire only the first time the player enters.")]
        [SerializeField] private bool _once = true;

        private bool _fired;

        public List<Enemy> Enemies => _enemies;

        private void Reset()
        {
            foreach (BoxCollider box in GetComponents<BoxCollider>()) box.isTrigger = true;
            gameObject.layer = 2; // Ignore Raycast
        }

        private void OnTriggerEnter(Collider other)
        {
            if (_once && _fired) return;
            if (!IsPlayer(other)) return;

            _fired = true;
            if (_delay > 0f) StartCoroutine(FireAfterDelay());
            else Fire();
        }

        private static bool IsPlayer(Collider other)
        {
            if (other.CompareTag("Player")) return true;
            Transform root = other.attachedRigidbody != null ? other.attachedRigidbody.transform : other.transform.root;
            return root.CompareTag("Player");
        }

        private IEnumerator FireAfterDelay()
        {
            yield return new WaitForSeconds(_delay);
            Fire();
        }

        /// <summary>Wakes every enemy of the zone that is still alive.</summary>
        [ContextMenu("Fire")]
        public void Fire()
        {
            foreach (Enemy enemy in _enemies)
                if (enemy != null) enemy.TriggerHostile();
        }

        private void OnDrawGizmos()
        {
            BoxCollider[] boxes = GetComponents<BoxCollider>();
            if (boxes.Length == 0) return;

            Gizmos.matrix = transform.localToWorldMatrix;
            foreach (BoxCollider box in boxes)
            {
                Gizmos.color = _fired ? new Color(0.5f, 0.5f, 0.5f, 0.08f) : new Color(1f, 0.35f, 0.1f, 0.12f);
                Gizmos.DrawCube(box.center, box.size);
                Gizmos.color = _fired ? Color.gray : new Color(1f, 0.35f, 0.1f, 1f);
                Gizmos.DrawWireCube(box.center, box.size);
            }

            Gizmos.matrix = Matrix4x4.identity;
            Vector3 from = transform.TransformPoint(boxes[0].center);
            foreach (Enemy enemy in _enemies)
                if (enemy != null) Gizmos.DrawLine(from, enemy.transform.position + Vector3.up);
        }
    }
}
