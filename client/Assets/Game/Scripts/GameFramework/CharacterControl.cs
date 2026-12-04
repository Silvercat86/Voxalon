using UnityEngine;

public readonly struct CharacterControlIntent
{
    public readonly Vector2 Move;
    public readonly Vector2 Look;
    public readonly bool JumpPressed;
    public readonly bool SprintHeld;
    public readonly bool InteractPressed;

    public CharacterControlIntent(Vector2 move, Vector2 look, bool jumpPressed, bool sprintHeld, bool interactPressed)
    {
        Move = Vector2.ClampMagnitude(move, 1f);
        Look = look;
        JumpPressed = jumpPressed;
        SprintHeld = sprintHeld;
        InteractPressed = interactPressed;
    }
}

public interface ICharacterControlSource
{
    CharacterControlIntent ReadCharacterIntent();
}

public interface ICharacterMotor
{
    Vector3 Position { get; }
    Vector3 Velocity { get; }
    bool IsGrounded { get; }
    void Simulate(CharacterControlIntent intent, float deltaSeconds);
    void AddImpulse(Vector3 impulse);
}
