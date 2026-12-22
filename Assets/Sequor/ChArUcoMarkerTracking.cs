#if SEQUOR_SDK
// Adapted from QuestArUcoMarkerTracking, Copyright (c) 2025 Takashi Yoshinaga. See THIRD_PARTY_NOTICES.md.
using OpenCVForUnity.Calib3dModule;
using OpenCVForUnity.CoreModule;
using OpenCVForUnity.ImgprocModule;
using OpenCVForUnity.ObjdetectModule;
using OpenCVForUnity.UnityIntegration;
using OpenCVForUnity.UnityIntegration.Helper.Source2Mat;
using PoseData = OpenCVForUnity.UnityIntegration.OpenCVARUtils.PoseData;
using System;
using System.Collections.Generic;
using UnityEngine;

namespace TryAR.MarkerTracking
{
    /// <summary>
    /// ChArUco marker detection and tracking component.
    /// Handles detection of ChArUco boards in camera frames and provides pose estimation.
    /// </summary>
    public class ChArUcoMarkerTracking : MonoBehaviour
    {
        /// <summary>
        /// The ArUco dictionary to use for marker detection.
        /// </summary>
        [SerializeField] private ArUcoDictionary _dictionaryId = ArUcoDictionary.DICT_4X4_50;

        [Space(10)]

        /// <summary>
        /// The length of the markers' side in meters.
        /// </summary>
        [SerializeField] private float _markerLength = 0.03f;

        /// <summary>
        /// The length of a chessboard square side in meters.
        /// </summary>
        [SerializeField] private float _squareLength = 0.05f;

        /// <summary>
        /// Number of squares in X direction for ChArUco board.
        /// </summary>
        [SerializeField] private int _squaresX = 5;

        /// <summary>
        /// Number of squares in Y direction for ChArUco board.
        /// </summary>
        [SerializeField] private int _squaresY = 4;

        /// <summary>
        /// Minimum number of ChArUco markers needed for detection.
        /// </summary>
        [SerializeField] private int _charucoMinMarkers = 2;

        /// <summary>
        /// Coefficient for low-pass filter (0-1). Higher values mean more smoothing.
        /// </summary>
        [Range(0, 1)]
        [SerializeField] private float _poseFilterCoefficient = 0.5f;

        /// <summary>
        /// Division factor for input image resolution. Higher values improve performance but reduce detection accuracy.
        /// </summary>
        [SerializeField] private int _divideNumber = 1;

        /// <summary>
        /// Read-only access to the divide number value
        /// </summary>
        public int DivideNumber => _divideNumber;

        // OpenCV matrices for image processing
        private Mat _processingRgbMat;
        private Mat _originalWebcamMat;
        private Mat _halfSizeMat;
        private Mat _cameraIntrinsicMatrix;
        private MatOfDouble _cameraDistortionCoeffs;

        // ArUco detection related mats and variables
        private Mat _detectedMarkerIds;
        private List<Mat> _detectedMarkerCorners;
        private List<Mat> _rejectedMarkerCandidates;
        private Dictionary _markerDictionary;
        private ArucoDetector _arucoDetector;

        // ChArUco specific variables
        private Mat _charucoCorners;
        private Mat _charucoIds;
        private CharucoBoard _charucoBoard;
        private CharucoDetector _charucoDetector;

        private bool _isReady = false;

        /// <summary>
        /// Read-only access to determine if tracking is ready
        /// </summary>
        public bool IsReady => _isReady;

        // ========== NEW: Board detection state ==========
        private bool _isBoardDetected = false;

        /// <summary>
        /// Whether the ChArUco board was successfully detected and posed in the current frame.
        /// </summary>
        public bool IsBoardDetected => _isBoardDetected;
        // ================================================

        /// <summary>
        /// Dictionary storing previous pose data for each marker ID for smoothing
        /// </summary>
        private Dictionary<int, PoseData> _prevPoseDataDictionary = new Dictionary<int, PoseData>();

        /// <summary>
        /// Previous pose data for the board for smoothing
        /// </summary>
        private PoseData _prevPoseData = new PoseData();

        /// <summary>
        /// Temporary Texture2D for converting camera texture to OpenCV Mat.
        /// </summary>
        private Texture2D m_cameraTexture;


        /// <summary>
        /// Initialize the marker tracking system with camera parameters
        /// </summary>
        public void Initialize(int imageWidth, int imageHeight, float cx, float cy, float fx, float fy)
        {
            InitializeMatrices(imageWidth, imageHeight, cx, cy, fx, fy);
        }

        /// <summary>
        /// Initialize all OpenCV matrices and detector parameters
        /// </summary>
        private void InitializeMatrices(int originalWidth, int originalHeight, float cX, float cY, float fX, float fY)
        {
            int processingWidth = originalWidth / _divideNumber;
            int processingHeight = originalHeight / _divideNumber;
            fX = fX / _divideNumber;
            fY = fY / _divideNumber;
            cX = cX / _divideNumber;
            cY = cY / _divideNumber;

            _cameraIntrinsicMatrix = new Mat(3, 3, CvType.CV_64FC1);
            _cameraIntrinsicMatrix.put(0, 0, fX);
            _cameraIntrinsicMatrix.put(0, 1, 0);
            _cameraIntrinsicMatrix.put(0, 2, cX);
            _cameraIntrinsicMatrix.put(1, 0, 0);
            _cameraIntrinsicMatrix.put(1, 1, fY);
            _cameraIntrinsicMatrix.put(1, 2, cY);
            _cameraIntrinsicMatrix.put(2, 0, 0);
            _cameraIntrinsicMatrix.put(2, 1, 0);
            _cameraIntrinsicMatrix.put(2, 2, 1.0f);

            _cameraDistortionCoeffs = new MatOfDouble(0, 0, 0, 0);

            _originalWebcamMat = new Mat(originalHeight, originalWidth, CvType.CV_8UC4);
            _halfSizeMat = new Mat(processingHeight, processingWidth, CvType.CV_8UC4);
            _processingRgbMat = new Mat(processingHeight, processingWidth, CvType.CV_8UC3);

            _detectedMarkerIds = new Mat();
            _detectedMarkerCorners = new List<Mat>();
            _rejectedMarkerCandidates = new List<Mat>();
            _markerDictionary = Objdetect.getPredefinedDictionary((int)_dictionaryId);

            DetectorParameters detectorParams = new DetectorParameters();
            detectorParams.set_minDistanceToBorder(3);
            detectorParams.set_useAruco3Detection(true);
            detectorParams.set_cornerRefinementMethod(Objdetect.CORNER_REFINE_SUBPIX);
            detectorParams.set_minSideLengthCanonicalImg(16);
            detectorParams.set_errorCorrectionRate(0.8);
            RefineParameters refineParameters = new RefineParameters(10f, 3f, true);

            _arucoDetector = new ArucoDetector(_markerDictionary, detectorParams, refineParameters);

            _charucoCorners = new Mat();
            _charucoIds = new Mat();
            _charucoBoard = new CharucoBoard(new Size(_squaresX, _squaresY), _squareLength, _markerLength, _markerDictionary);

            CharucoParameters charucoParameters = new CharucoParameters();
            charucoParameters.set_cameraMatrix(_cameraIntrinsicMatrix);
            charucoParameters.set_distCoeffs(_cameraDistortionCoeffs);
            charucoParameters.set_minMarkers(_charucoMinMarkers);

            _charucoDetector = new CharucoDetector(_charucoBoard, charucoParameters, detectorParams, refineParameters);

            m_cameraTexture = new Texture2D(originalWidth, originalHeight, TextureFormat.RGBA32, false);

            _isReady = true;
        }

        /// <summary>
        /// Release all OpenCV resources
        /// </summary>
        private void ReleaseResources()
        {
            Debug.Log("Releasing ChArUco tracking resources");

            if (_processingRgbMat != null)
                _processingRgbMat.Dispose();

            if (_originalWebcamMat != null)
                _originalWebcamMat.Dispose();

            if (_halfSizeMat != null)
                _halfSizeMat.Dispose();

            if (_arucoDetector != null)
                _arucoDetector.Dispose();

            if (_detectedMarkerIds != null)
                _detectedMarkerIds.Dispose();

            foreach (var corner in _detectedMarkerCorners)
            {
                corner.Dispose();
            }
            _detectedMarkerCorners.Clear();

            foreach (var rejectedCorner in _rejectedMarkerCandidates)
            {
                rejectedCorner.Dispose();
            }
            _rejectedMarkerCandidates.Clear();

            if (_charucoCorners != null)
                _charucoCorners.Dispose();

            if (_charucoIds != null)
                _charucoIds.Dispose();

            if (_charucoBoard != null)
                _charucoBoard.Dispose();

            if (_charucoDetector != null)
                _charucoDetector.Dispose();
        }

        /// <summary>
        /// Handle errors that occur during tracking operations
        /// </summary>
        public void HandleError(Source2MatHelperErrorCode errorCode, string message)
        {
            Debug.Log("ChArUco tracking error: " + errorCode + ":" + message);
        }

        /// <summary>
        /// Detect ChArUco markers in the provided webcam texture
        /// </summary>
        public void DetectMarker(Texture webCamTexture, Texture2D resultTexture = null)
        {
            if (_isReady)
            {
                if (webCamTexture == null)
                {
                    return;
                }

                OpenCVMatUtils.TextureToTexture2D(webCamTexture, m_cameraTexture);
                OpenCVMatUtils.Texture2DToMat(m_cameraTexture, _originalWebcamMat);

                Imgproc.resize(_originalWebcamMat, _halfSizeMat, _halfSizeMat.size());
                Imgproc.cvtColor(_halfSizeMat, _processingRgbMat, Imgproc.COLOR_RGBA2RGB);

                _detectedMarkerIds.create(0, 1, CvType.CV_32S);
                _detectedMarkerCorners.Clear();
                _rejectedMarkerCandidates.Clear();

                _arucoDetector.detectMarkers(_processingRgbMat, _detectedMarkerCorners, _detectedMarkerIds, _rejectedMarkerCandidates);
                _arucoDetector.refineDetectedMarkers(_processingRgbMat, _charucoBoard, _detectedMarkerCorners, _detectedMarkerIds, _rejectedMarkerCandidates);

                if (_detectedMarkerCorners.Count == _detectedMarkerIds.total() || _detectedMarkerIds.total() == 0){
                    Objdetect.drawDetectedMarkers(_processingRgbMat, _detectedMarkerCorners, _detectedMarkerIds, new Scalar(0, 255, 0));
                }

                if (_detectedMarkerIds.total() > 0)
                {
                    _charucoDetector.detectBoard(_processingRgbMat, _charucoCorners, _charucoIds, _detectedMarkerCorners, _detectedMarkerIds);

                    if (_charucoCorners.total() == _charucoIds.total() || _charucoIds.total() == 0)
                        Objdetect.drawDetectedCornersCharuco(_processingRgbMat, _charucoCorners, _charucoIds, new Scalar(0, 0, 255));
                }

                if (resultTexture != null)
                {
                    OpenCVMatUtils.MatToTexture2D(_processingRgbMat, resultTexture);
                }
            }
        }

        /// <summary>
        /// Estimate pose for ChArUco board and update corresponding game object
        /// </summary>
        public void EstimatePose(GameObject targetObject, Transform camTransform)
        {
            // ========== NEW: Reset detection flag each frame ==========
            _isBoardDetected = false;
            // ==========================================================

            if (!_isReady || targetObject == null)
            {
                return;
            }

            if (_charucoCorners == null || _charucoIds == null ||
                _charucoCorners.total() == 0 || _charucoIds.total() == 0 ||
                _charucoCorners.total() != _charucoIds.total() || _charucoIds.total() < 4)
                return;

            using (Mat rvec = new Mat(1, 1, CvType.CV_64FC3))
            using (Mat tvec = new Mat(1, 1, CvType.CV_64FC3))
            using (Mat objectPoints = new Mat())
            using (Mat imagePoints = new Mat())
            {
                List<Mat> charucoCorners_list = new List<Mat>();
                for (int i = 0; i < _charucoCorners.rows(); i++)
                {
                    charucoCorners_list.Add(_charucoCorners.row(i));
                }
                _charucoBoard.matchImagePoints(charucoCorners_list, _charucoIds, objectPoints, imagePoints);

                MatOfPoint3f objectPoints_p3f = new MatOfPoint3f(objectPoints);
                MatOfPoint2f imagePoints_p3f = new MatOfPoint2f(imagePoints);

                try
                {
                    Calib3d.solvePnP(objectPoints_p3f, imagePoints_p3f, _cameraIntrinsicMatrix,
                        _cameraDistortionCoeffs, rvec, tvec);

                    double[] rvecArr = new double[3];
                    rvec.get(0, 0, rvecArr);
                    double[] tvecArr = new double[3];
                    tvec.get(0, 0, tvecArr);
                    PoseData poseData = OpenCVARUtils.ConvertRvecTvecToPoseData(rvecArr, tvecArr);

                    poseData.Rot = poseData.Rot * Quaternion.Euler(180, 0, 0);

                    if (_prevPoseData.Pos != Vector3.zero)
                    {
                        float t = _poseFilterCoefficient;
                        poseData.Pos = Vector3.Lerp(poseData.Pos, _prevPoseData.Pos, t);
                        poseData.Rot = Quaternion.Slerp(poseData.Rot, _prevPoseData.Rot, t);
                    }

                    _prevPoseData = poseData;

                    var arMatrix = OpenCVARUtils.ConvertPoseDataToMatrix(ref poseData, true);
                    arMatrix = camTransform.localToWorldMatrix * arMatrix;
                    OpenCVARUtils.SetTransformFromMatrix(targetObject.transform, ref arMatrix);

                    // ========== NEW: Mark detection as successful ==========
                    _isBoardDetected = true;
                    // =======================================================
                }
                catch (CvException e)
                {
                    Debug.LogWarning("EstimatePose error: " + e);
                }
            }
        }

        /// <summary>
        /// Explicitly release resources when the object is disposed
        /// </summary>
        public void Dispose()
        {
            ReleaseResources();
        }

        void OnDestroy()
        {
            ReleaseResources();
        }

        public enum ArUcoDictionary
        {
            DICT_4X4_50 = Objdetect.DICT_4X4_50,
            DICT_4X4_100 = Objdetect.DICT_4X4_100,
            DICT_4X4_250 = Objdetect.DICT_4X4_250,
            DICT_4X4_1000 = Objdetect.DICT_4X4_1000,
            DICT_5X5_50 = Objdetect.DICT_5X5_50,
            DICT_5X5_100 = Objdetect.DICT_5X5_100,
            DICT_5X5_250 = Objdetect.DICT_5X5_250,
            DICT_5X5_1000 = Objdetect.DICT_5X5_1000,
            DICT_6X6_50 = Objdetect.DICT_6X6_50,
            DICT_6X6_100 = Objdetect.DICT_6X6_100,
            DICT_6X6_250 = Objdetect.DICT_6X6_250,
            DICT_6X6_1000 = Objdetect.DICT_6X6_1000,
            DICT_7X7_50 = Objdetect.DICT_7X7_50,
            DICT_7X7_100 = Objdetect.DICT_7X7_100,
            DICT_7X7_250 = Objdetect.DICT_7X7_250,
            DICT_7X7_1000 = Objdetect.DICT_7X7_1000,
            DICT_ARUCO_ORIGINAL = Objdetect.DICT_ARUCO_ORIGINAL,
        }
    }
}
#endif
