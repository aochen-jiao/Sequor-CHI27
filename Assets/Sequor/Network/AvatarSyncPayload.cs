// =============================================================================
// AvatarSyncPayload.cs
// 网络传输的数据结构，无 Photon Fusion 依赖。
//
// 两种消息类型：
//   RoomInitPayload   — 连接建立后发送一次，同步本地房间的 marker 布置
//   MotionFramePayload — 作为 Fusion 最新状态同步的数据载体，包含头部运动 + 意图推理结果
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
    // 房间初始化（一次性）
    // -------------------------------------------------------------------------

    /// <summary>
    /// 在建立连接或房间布置更新后，将本地 ArUco marker 位置同步给对端。
    /// 所有位置/旋转均相对于本地 ChArUco 校准原点。
    /// </summary>
    [Serializable]
    public class RoomInitPayload
    {
        public string messageType = "room_init";
        public long   timestampMs;
        public MarkerData[] markers;
    }

    /// <summary>单个 ArUco marker 的位姿（相对校准原点）。</summary>
    [Serializable]
    public class MarkerData
    {
        public int   markerId;
        public float posX, posY, posZ;
        public float rotX, rotY, rotZ, rotW;
    }

    // -------------------------------------------------------------------------
    // 运动帧（持续高频）
    // -------------------------------------------------------------------------

    /// <summary>
    /// 作为远端“最新状态”快照被同步。
    /// 包含头部 6-DOF 位姿、速度，以及意图推理概率分布。
    /// 所有位置/旋转均相对于本地 ChArUco 校准原点。
    /// </summary>
    [Serializable]
    public class MotionFramePayload
    {
        public string messageType = "motion_frame";
        public long   timestampMs;

        // 头部位姿（相对校准原点）
        public float headPosX, headPosY, headPosZ;
        public float headRotX, headRotY, headRotZ, headRotW;
        public float headLookYawDeg, headLookPitchDeg, headLookConfidence;
        public float bodyFacingYawDeg, turnInPlaceConfidence;
        // 手部目标：位置是相对发送端 body-facing/head 的 body-local offset，不是房间绝对坐标。
        public bool leftHandTracked, rightHandTracked;
        public float leftHandPosX, leftHandPosY, leftHandPosZ;
        public float leftHandRotX, leftHandRotY, leftHandRotZ, leftHandRotW;
        public float rightHandPosX, rightHandPosY, rightHandPosZ;
        public float rightHandRotX, rightHandRotY, rightHandRotZ, rightHandRotW;
        // 手指 curl：0 = 伸直，1 = 完全弯曲。顺序为 Thumb/Index/Middle/Ring/Pinky。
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

        // 线速度 / 角速度（相对校准原点坐标系）
        public float velX, velY, velZ;
        public float angVelX, angVelY, angVelZ;

        // 意图推理输出
        public float idleProb;          // P(用户处于 idle 状态)
        public float confidence;         // 0~1，预测置信度
        public float directedness;       // 0~1，运动目标性
        public bool  walkGateOpen;       // 发送端本地推理的 walk gate 决策
        public float targetEntropy;      // 目标分布的信息熵
        public int   topTargetIndex;     // 最可能目标的 index（-1 = idle）
        public int   topTargetMarkerId;  // 最可能目标对应的 marker ID（-1 = idle）
        public int[] targetMarkerIds;    // 与 targetProbs 一一对应的 marker ID 顺序
        public float[] targetProbs;      // 各目标概率数组，长度与本地 marker 数量一致

        // 语义交互状态（发送端识别，接收端 retarget）
        public int semanticTargetMarkerId = -1;
        public int remotePoseState = (int)RemotePoseState.Standing;
        public int remoteInteractionState = (int)RemoteInteractionState.None;
        public float interactionConfidence;

        // ── 便捷方法 ─────────────────────────────────────────────────────────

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
