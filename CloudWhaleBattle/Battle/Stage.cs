using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using CloudWhaleBattle.Engine;

namespace CloudWhaleBattle.Battle
{
    /// <summary>캔버스, 그림 묶음, 효과 목록을 함께 들고 다니는 무대.</summary>
    public sealed class Stage
    {
        public const int ZWhale = 10, ZScale = 11, ZRope = 15, ZKnight = 20, ZEffect = 30;

        private readonly List<SpriteEffect> _effects = new();

        public Canvas Canvas { get; }
        public SpriteLibrary Sprites { get; }
        public double Width { get; }
        public double Height { get; }
        /// <summary>작업 표시줄 위 가장자리 = 기사들이 서는 땅.</summary>
        public double GroundY => Height;
        public Random Rng { get; } = new();

        public Stage(Canvas canvas, SpriteLibrary sprites, double width, double height)
        {
            Canvas = canvas; Sprites = sprites; Width = width; Height = height;
        }

        public Actor AddActor(SpriteSheet sheet, double scale, double anchorX, double anchorY, int z)
        {
            var actor = new Actor(sheet, scale, anchorX, anchorY, z);
            Canvas.Children.Add(actor.View);
            return actor;
        }

        public void Add(UIElement element, int z)
        {
            Panel.SetZIndex(element, z);
            Canvas.Children.Add(element);
        }

        public void Remove(UIElement element) => Canvas.Children.Remove(element);

        public void Clear()
        {
            _effects.Clear();
            Canvas.Children.Clear();
        }

        public void UpdateEffects(double dt)
        {
            for (int i = _effects.Count - 1; i >= 0; i--)
            {
                if (!_effects[i].Update(dt))
                {
                    Remove(_effects[i].Actor.View);
                    _effects.RemoveAt(i);
                }
            }
        }

        public SpriteEffect Spawn(SpriteSheet sheet, string anim, Point at, double scale = 1, double life = 0)
        {
            var actor = AddActor(sheet, scale, 0.5, 0.5, ZEffect);
            actor.X = at.X; actor.Y = at.Y;
            actor.Play(anim, restart: true);
            var fx = new SpriteEffect(actor, life);
            _effects.Add(fx);
            actor.Update(0);
            actor.Sync();
            return fx;
        }

        public void Sparks(Point at, int count)
        {
            for (int i = 0; i < count; i++)
            {
                var p = new Point(at.X + Rng.Next(-14, 15), at.Y + Rng.Next(-12, 9));
                var fx = Spawn(Sprites.Spark, "spark", p, 0.7 + Rng.NextDouble() * 0.6);
                fx.Vx = Rng.Next(-60, 61);
                fx.Vy = -40 - Rng.Next(60);
            }
        }

        public void CloudPuff(Point at, double scale, double vx = 0, double vy = 0)
        {
            var fx = Spawn(Sprites.Puff, "puff", at, scale);
            fx.Vx = vx; fx.Vy = vy;
        }
    }

    /// <summary>날아가다 사라지는 일회성 스프라이트(반짝임, 연기, 떨어진 비늘).</summary>
    public sealed class SpriteEffect
    {
        private double _age;

        public Actor Actor { get; }
        public double Vx { get; set; }
        public double Vy { get; set; }
        public double Gravity { get; set; }
        public double Spin { get; set; }
        /// <summary>0이면 애니메이션이 끝날 때 사라짐. 0보다 크면 그 시간 동안 페이드하며 유지.</summary>
        public double Life { get; set; }

        public SpriteEffect(Actor actor, double life) { Actor = actor; Life = life; }

        /// <summary>false를 돌려주면 무대에서 지웁니다.</summary>
        public bool Update(double dt)
        {
            _age += dt;
            Vy += Gravity * dt;
            Actor.X += Vx * dt;
            Actor.Y += Vy * dt;
            Actor.Rotation += Spin * dt;
            Actor.Update(dt);
            if (Life > 0) Actor.Opacity = Math.Clamp(1.5 * (1 - _age / Life), 0, 1);
            Actor.Sync();
            return Life > 0 ? _age < Life : !Actor.Finished;
        }
    }
}
