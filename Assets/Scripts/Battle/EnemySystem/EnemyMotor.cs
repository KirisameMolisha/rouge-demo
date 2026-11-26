using UnityEngine;

namespace Rouge.Battle.EnemySystem
{
    /// <summary>敌人移动执行器：只写 Rigidbody2D.velocity，不含 AI 决策。</summary>
    [DisallowMultipleComponent]
    public sealed class EnemyMotor : MonoBehaviour
    {
        [SerializeField] private Rigidbody2D body;

        public void Configure(Rigidbody2D rigidbody2D)
        {
            body = rigidbody2D;
        }

        private void Awake()
        {
            if (body == null)
            {
                body = GetComponent<Rigidbody2D>();
            }
        }

        public void Move(Vector2 velocity)
        {
            if (body != null)
            {
                body.velocity = velocity;
            }
        }

        public void MoveTowards(Vector2 target, float speed)
        {
            Vector2 position = transform.position;
            Vector2 direction = target - position;
            if (direction.sqrMagnitude <= 0.0001f)
            {
                Stop();
                return;
            }

            Move(direction.normalized * speed);
        }

        public void Stop()
        {
            if (body != null)
            {
                body.velocity = Vector2.zero;
            }
        }

        public void ResetForSpawn()
        {
            Stop();
        }
    }
}
