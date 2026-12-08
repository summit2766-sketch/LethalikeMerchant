using UnityEngine;

// Carries PhysX's contact point and pre-impact speed to the host's sound/hearing pass.
public sealed class LootImpact : MonoBehaviour
{
    internal Cart cart;
    internal int index;

    void OnCollisionEnter(Collision collision)
    {
        if(cart && collision.contactCount>0)
            cart.Impact(index,collision.GetContact(0).point,collision.relativeVelocity.magnitude);
    }
}
