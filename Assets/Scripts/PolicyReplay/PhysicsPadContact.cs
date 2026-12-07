using UnityEngine;

namespace ARUMI.PolicyReplay
{
    /// <summary>Records real Unity physics contacts for one proxy finger pad.</summary>
    public sealed class PhysicsPadContact : MonoBehaviour
    {
        private Collider cube;
        private bool hasCubeContact;
        public bool HasCubeContact => hasCubeContact;

        public void Track(Collider target) { cube = target; }
        public void ResetContact() { hasCubeContact = false; }

        private void OnCollisionEnter(Collision collision) { Check(collision, true); }
        private void OnCollisionStay(Collision collision) { Check(collision, true); }
        private void OnCollisionExit(Collision collision) { Check(collision, false); }

        private void Check(Collision collision, bool inContact)
        {
            if (cube != null && collision.collider == cube)
                hasCubeContact = inContact;
        }
    }
}
