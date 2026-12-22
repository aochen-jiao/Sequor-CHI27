// =============================================================================
// AvatarSyncPayload.cs
// Network payloads with no dependency on Photon Fusion.
//
// The protocol uses two message types.
//   RoomInitPayload shares the local marker layout when capture starts.
//   MotionFramePayload carries the latest head motion and intent estimates through Fusion.
// =============================================================================

using System;
using UnityEngine;

namespace TryAR.Network
{
    public enum RemotePoseState
    {
        Standing = 0,
        Sitting = 1,
        Walking = 2,
        Turning = 3,
    }

    public enum RemoteInteractionState
    {
        None = 0,
        ChairApproach = 1,
        SitCandidate = 2,
        Sitting = 3,
    }

    // -------------------------------------------------------------------------
    // Room initialization
    // -------------------------------------------------------------------------

    /// <summary>
    /// Shares the local ArUco marker layout with the other headset.
    /// Marker positions and rotations are relative to the local ChArUco origin.
    /// </summary>
    [Serializable]
    public class RoomInitPayload
    {
        public string messageType = "room_init";
        public long   timestampMs;
        public MarkerData[] markers;
    }

    /// <summary>Pose of one ArUco marker relative to the calibration origin.</summary>
    [Serializable]
    public class MarkerData
    {
        public int   markerId;
        public float posX, posY, posZ;
        public float rotX, rotY, rotZ, rotW;
    }

    // -------------------------------------------------------------------------
    // Continuous motion updates
    // -------------------------------------------------------------------------

    /// <summary>
    /// A snapshot of the sender's latest state.
    /// Includes the six-degree-of-freedom head pose, velocities and intent distribution.
    /// Head pose and velocities use the local ChArUco frame. Body offsets are described below.
    /// </summary>
    [Serializable]
    public class MotionFramePayload
    {
        public string messageType = "motion_frame";
        public long   timestampMs;

        // Head pose relative to the calibration origin.
        public float headPosX, headPosY, headPosZ;
        public float headRotX, headRotY, headRotZ, headRotW;
        public float headLookYawDeg, headLookPitchDeg, headLookConfidence;
        public float bodyFacingYawDeg, turnInPlaceConfidence;
        // Hand positions are offsets from the head in the sender's body-facing frame.
        public bool leftHandTracked, rightHandTracked;
        public float leftHandPosX, leftHandPosY, leftHandPosZ;
        public float leftHandRotX, leftHandRotY, leftHandRotZ, leftHandRotW;
        public float rightHandPosX, rightHandPosY, rightHandPosZ;
        public float rightHandRotX, rightHandRotY, rightHandRotZ, rightHandRotW;
        // Finger curl ranges from 0 (straight) to 1 (fully bent), ordered thumb, index, middle, ring, pinky.
        public bool leftFingersTracked, rightFingersTracked;
        public float leftThumbCurl, leftIndexCurl, leftMiddleCurl, leftRingCurl, leftPinkyCurl;
        public float rightThumbCurl, rightIndexCurl, rightMiddleCurl, rightRingCurl, rightPinkyCurl;

        // Body tracking upper body joints (body-local offsets relative to head, same space as hands)
        public bool bodyJointsTracked;
        public bool armsTracked;
        public bool spineTracked;
        public bool legsTracked;
        public float leftShoulderPosX, leftShoulderPosY, leftShoulderPosZ;
        public float rightShoulderPosX, rightShoulderPosY, rightShoulderPosZ;
        public float leftElbowPosX, leftElbowPosY, leftElbowPosZ;
        public float rightElbowPosX, rightElbowPosY, rightElbowPosZ;
        public float leftWristPosX, leftWristPosY, leftWristPosZ;
        public float rightWristPosX, rightWristPosY, rightWristPosZ;

        // Body tracking spine joints (body-local offsets)
        public float hipsPosX, hipsPosY, hipsPosZ;
        public float spineLowerPosX, spineLowerPosY, spineLowerPosZ;
        public float spineMiddlePosX, spineMiddlePosY, spineMiddlePosZ;
        public float spineUpperPosX, spineUpperPosY, spineUpperPosZ;
        public float neckPosX, neckPosY, neckPosZ;

        // Body tracking leg joints (body-local offsets, FullBody mode)
        public float leftUpperLegPosX, leftUpperLegPosY, leftUpperLegPosZ;
        public float leftLowerLegPosX, leftLowerLegPosY, leftLowerLegPosZ;
        public float leftFootPosX, leftFootPosY, leftFootPosZ;
        public float rightUpperLegPosX, rightUpperLegPosY, rightUpperLegPosZ;
        public float rightLowerLegPosX, rightLowerLegPosY, rightLowerLegPosZ;
        public float rightFootPosX, rightFootPosY, rightFootPosZ;

        // Linear and angular velocities in the calibrated frame.
        public float velX, velY, velZ;
        public float angVelX, angVelY, angVelZ;

        // Intent prediction
        public float idleProb;          // Probability that the user is idle.
        public float confidence;         // Prediction confidence in [0, 1].
        public float directedness;       // Strength of goal-directed motion in [0, 1].
        public bool  walkGateOpen;       // Walking gate state inferred on the sender.
        public float targetEntropy;      // Normalized entropy of the destination probabilities.
        public int   topTargetIndex;     // Index of the most likely destination, or -1 if unavailable.
        public int   topTargetMarkerId;  // Marker ID of the most likely destination, or -1 if unavailable.
        public int[] targetMarkerIds;    // Marker IDs in the same order as targetProbs.
        public float[] targetProbs;      // One probability per source destination.

        // The sender detects interactions and the receiver adapts them to local objects.
        public int semanticTargetMarkerId = -1;
        public int remotePoseState = (int)RemotePoseState.Standing;
        public int remoteInteractionState = (int)RemoteInteractionState.None;
        public float interactionConfidence;

        // ── Convenience methods ────────────────────────────────────────────────

        public Vector3    HeadPosition => new Vector3(headPosX, headPosY, headPosZ);
        public Quaternion HeadRotation => new Quaternion(headRotX, headRotY, headRotZ, headRotW);
        public Vector3    LeftHandPosition => new Vector3(leftHandPosX, leftHandPosY, leftHandPosZ);
        public Quaternion LeftHandRotation => new Quaternion(leftHandRotX, leftHandRotY, leftHandRotZ, leftHandRotW);
        public Vector3    RightHandPosition => new Vector3(rightHandPosX, rightHandPosY, rightHandPosZ);
        public Quaternion RightHandRotation => new Quaternion(rightHandRotX, rightHandRotY, rightHandRotZ, rightHandRotW);
        public Vector3    LeftShoulderPosition => new Vector3(leftShoulderPosX, leftShoulderPosY, leftShoulderPosZ);
        public Vector3    RightShoulderPosition => new Vector3(rightShoulderPosX, rightShoulderPosY, rightShoulderPosZ);
        public Vector3    LeftElbowPosition => new Vector3(leftElbowPosX, leftElbowPosY, leftElbowPosZ);
        public Vector3    RightElbowPosition => new Vector3(rightElbowPosX, rightElbowPosY, rightElbowPosZ);
        public Vector3    LeftWristPosition => new Vector3(leftWristPosX, leftWristPosY, leftWristPosZ);
        public Vector3    RightWristPosition => new Vector3(rightWristPosX, rightWristPosY, rightWristPosZ);
        public Vector3    HipsPosition => new Vector3(hipsPosX, hipsPosY, hipsPosZ);
        public Vector3    SpineLowerPosition => new Vector3(spineLowerPosX, spineLowerPosY, spineLowerPosZ);
        public Vector3    SpineMiddlePosition => new Vector3(spineMiddlePosX, spineMiddlePosY, spineMiddlePosZ);
        public Vector3    SpineUpperPosition => new Vector3(spineUpperPosX, spineUpperPosY, spineUpperPosZ);
        public Vector3    NeckPosition => new Vector3(neckPosX, neckPosY, neckPosZ);
        public Vector3    LeftUpperLegPosition => new Vector3(leftUpperLegPosX, leftUpperLegPosY, leftUpperLegPosZ);
        public Vector3    LeftLowerLegPosition => new Vector3(leftLowerLegPosX, leftLowerLegPosY, leftLowerLegPosZ);
        public Vector3    LeftFootPosition => new Vector3(leftFootPosX, leftFootPosY, leftFootPosZ);
        public Vector3    RightUpperLegPosition => new Vector3(rightUpperLegPosX, rightUpperLegPosY, rightUpperLegPosZ);
        public Vector3    RightLowerLegPosition => new Vector3(rightLowerLegPosX, rightLowerLegPosY, rightLowerLegPosZ);
        public Vector3    RightFootPosition => new Vector3(rightFootPosX, rightFootPosY, rightFootPosZ);
        public Vector3    Velocity     => new Vector3(velX, velY, velZ);
        public Vector3    AngularVelocity => new Vector3(angVelX, angVelY, angVelZ);

        public override string ToString() =>
            $"[MotionFrame t={timestampMs} pos=({headPosX:F2},{headPosY:F2},{headPosZ:F2}) " +
            $"idle={idleProb:F2} conf={confidence:F2} gate={(walkGateOpen ? 1 : 0)} topMarker={topTargetMarkerId}]";
    }
}
