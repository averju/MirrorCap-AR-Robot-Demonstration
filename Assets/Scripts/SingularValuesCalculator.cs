//#if UNITY_EDITOR
//using UnityEditor;
//#endif
//using UnityEngine;
//using System;

//[ExecuteAlways]
//[RequireComponent(typeof(MeshFilter), typeof(MeshRenderer))]
//public class ManipulabilityEllipsoidGenerator : MonoBehaviour
//{
//    [Header("Real Robot Angle Source")]
//    public MapRealRobot mapRealRobot;

//    [Header("Joint Angles in Radians (Read Only)")]
//    [SerializeField] private float angle1Rad;
//    [SerializeField] private float angle2Rad;
//    [SerializeField] private float angle3Rad;
//    [SerializeField] private float angle4Rad;
//    [SerializeField] private float angle5Rad;
//    [SerializeField] private float angle6Rad;
//    [SerializeField] private float angle7Rad;

//    [Header("Computed Singular Values (Full Jacobian)")]
//    [SerializeField] private float sigma1;
//    [SerializeField] private float sigma2;
//    [SerializeField] private float sigma3;
//    [SerializeField] private float sigma4;
//    [SerializeField] private float sigma5;
//    [SerializeField] private float sigma6;

//    [Header("Jacobian Matrix (6x7)")]
//    [SerializeField] private string[] jacobianValues = new string[6];

//    [Header("Mesh Resolution")]
//    [Tooltip("Overall scaling factor for the manipulability ellipsoid")]
//    public float sizeFactor = 1.0f;
//    public int longitudeSegments = 24;
//    public int latitudeSegments = 16;

//    private MeshFilter meshFilter;
//    private Mesh mesh;

//    void Start()
//    {
//        meshFilter = GetComponent<MeshFilter>();
//        mesh = new Mesh();
//        meshFilter.mesh = mesh;
//        GenerateSpheroid();
//    }

//    void Update()
//    {
//        GenerateSpheroid();
//    }

//    void GenerateSpheroid()
//    {
//        if (mapRealRobot == null)
//        {
//            Debug.LogWarning("MapRealRobot reference is missing!");
//            return;
//        }

//        // Convert angles to radians
//        angle1Rad = Mathf.Deg2Rad * mapRealRobot.Angle1;
//        angle2Rad = Mathf.Deg2Rad * mapRealRobot.Angle2;
//        angle3Rad = Mathf.Deg2Rad * mapRealRobot.Angle3;
//        angle4Rad = Mathf.Deg2Rad * mapRealRobot.Angle4;
//        angle5Rad = Mathf.Deg2Rad * mapRealRobot.Angle5;
//        angle6Rad = Mathf.Deg2Rad * mapRealRobot.Angle6;
//        angle7Rad = Mathf.Deg2Rad * mapRealRobot.Angle7;

//        float[] q = { angle1Rad, angle2Rad, angle3Rad, angle4Rad, angle5Rad, angle6Rad, angle7Rad };

//        double[,] J = GetJacobian(q);

//        // Display Jacobian in Inspector
//        for (int r = 0; r < 6; r++)
//        {
//            string row = "";
//            for (int c = 0; c < 7; c++)
//                row += $"{J[r, c]:F4}\t";
//            jacobianValues[r] = row;
//        }

//        double[] singularValues = SVD_SingularValuesFull(J);

//        sigma1 = (float)singularValues[0];
//        sigma2 = (float)singularValues[1];
//        sigma3 = (float)singularValues[2];
//        sigma4 = (float)singularValues[3];
//        sigma5 = (float)singularValues[4];
//        sigma6 = (float)singularValues[5];

//        // Generate ellipsoid mesh using only top 3 singular values (linear velocity)
//        // Apply size factor
//        GenerateEllipsoidMesh(sigma4 * sizeFactor, sigma5 * sizeFactor, sigma6 * sizeFactor);
//    }

//    double[,] GetJacobian(float[] jointAngles)
//    {
//        double[,] dh = {
//            {0, 0.333, 0, jointAngles[0]},
//            {0, 0, -Math.PI/2, jointAngles[1]},
//            {0, 0.316, Math.PI/2, jointAngles[2]},
//            {0.0825, 0, Math.PI/2, jointAngles[3]},
//            {-0.0825, 0.384, -Math.PI/2, jointAngles[4]},
//            {0, 0, Math.PI/2, jointAngles[5]},
//            {0.088, 0, Math.PI/2, jointAngles[6]},
//            {0, 0.107, 0, 0},
//            {0, 0, 0, -Math.PI/4},
//            {0.0, 0.1034, 0, 0}
//        };

//        double[,] T_EE = Matrix4x4Identity();
//        for (int i = 0; i < 10; i++)
//            T_EE = MatrixMultiply(T_EE, GetTFMat(i, dh));

//        double[,] J = new double[6, 10];
//        double[,] T = Matrix4x4Identity();

//        for (int i = 0; i < 10; i++)
//        {
//            T = MatrixMultiply(T, GetTFMat(i, dh));

//            double[] p = Subtract(GetColumn(T_EE, 3), GetColumn(T, 3));
//            double[] z = GetColumn(T, 2);

//            double[] cross = Cross(z, p);
//            for (int r = 0; r < 3; r++)
//            {
//                J[r, i] = cross[r];
//                J[r + 3, i] = z[r];
//            }
//        }

//        double[,] J7 = new double[6, 7];
//        for (int r = 0; r < 6; r++)
//            for (int c = 0; c < 7; c++)
//                J7[r, c] = J[r, c];

//        return J7;
//    }

//    double[,] GetTFMat(int i, double[,] dh)
//    {
//        double a = dh[i, 0];
//        double d = dh[i, 1];
//        double alpha = dh[i, 2];
//        double theta = dh[i, 3];

//        return new double[4, 4] {
//            {Math.Cos(theta), -Math.Sin(theta), 0, a},
//            {Math.Sin(theta)*Math.Cos(alpha), Math.Cos(theta)*Math.Cos(alpha), -Math.Sin(alpha), -Math.Sin(alpha)*d},
//            {Math.Sin(theta)*Math.Sin(alpha), Math.Cos(theta)*Math.Sin(alpha), Math.Cos(alpha), Math.Cos(alpha)*d},
//            {0,0,0,1}
//        };
//    }

//    double[,] Matrix4x4Identity()
//    {
//        double[,] I = new double[4, 4];
//        for (int i = 0; i < 4; i++) I[i, i] = 1;
//        return I;
//    }

//    double[,] MatrixMultiply(double[,] A, double[,] B)
//    {
//        double[,] C = new double[4, 4];
//        for (int i = 0; i < 4; i++)
//            for (int j = 0; j < 4; j++)
//                for (int k = 0; k < 4; k++)
//                    C[i, j] += A[i, k] * B[k, j];
//        return C;
//    }

//    double[] GetColumn(double[,] M, int col)
//    {
//        return new double[] { M[0, col], M[1, col], M[2, col] };
//    }

//    double[] Subtract(double[] a, double[] b)
//    {
//        return new double[] { a[0] - b[0], a[1] - b[1], a[2] - b[2] };
//    }

//    double[] Cross(double[] a, double[] b)
//    {
//        return new double[] {
//            a[1]*b[2]-a[2]*b[1],
//            a[2]*b[0]-a[0]*b[2],
//            a[0]*b[1]-a[1]*b[0]
//        };
//    }

//    // Full 6x7 Jacobian singular values
//    double[] SVD_SingularValuesFull(double[,] J)
//    {
//        // Compute J * J^T (6x6)
//        double[,] JJt = new double[6, 6];
//        for (int i = 0; i < 6; i++)
//            for (int j = 0; j < 6; j++)
//                for (int k = 0; k < 7; k++)
//                    JJt[i, j] += J[i, k] * J[j, k];

//        // Compute eigenvalues using Jacobi iteration
//        double[] eigenValues = JacobiEigenvalues(JJt, 1e-10, 100);

//        double[] s = new double[6];
//        for (int i = 0; i < 6; i++)
//            s[i] = Math.Sqrt(Math.Max(eigenValues[i], 0));

//        Array.Sort(s);
//        Array.Reverse(s);
//        return s;
//    }

//    // Jacobi iteration for symmetric 6x6
//    double[] JacobiEigenvalues(double[,] A, double tol, int maxIter)
//    {
//        double[,] M = (double[,])A.Clone();
//        int n = 6;

//        for (int iter = 0; iter < maxIter; iter++)
//        {
//            // Find largest off-diagonal
//            int p = 0, q = 1;
//            double max = 0;
//            for (int i = 0; i < n; i++)
//                for (int j = i + 1; j < n; j++)
//                    if (Math.Abs(M[i, j]) > max)
//                    {
//                        max = Math.Abs(M[i, j]);
//                        p = i; q = j;
//                    }

//            if (max < tol) break;

//            double theta = 0.5 * Math.Atan2(2 * M[p, q], M[q, q] - M[p, p]);
//            double c = Math.Cos(theta);
//            double s = Math.Sin(theta);

//            double Mpp = c * c * M[p, p] - 2 * s * c * M[p, q] + s * s * M[q, q];
//            double Mqq = s * s * M[p, p] + 2 * s * c * M[p, q] + c * c * M[q, q];
//            double Mpq = 0;

//            M[p, p] = Mpp;
//            M[q, q] = Mqq;
//            M[p, q] = Mpq;
//            M[q, p] = Mpq;

//            for (int r = 0; r < n; r++)
//            {
//                if (r != p && r != q)
//                {
//                    double Rip = c * M[r, p] - s * M[r, q];
//                    double Riq = s * M[r, p] + c * M[r, q];
//                    M[r, p] = Rip;
//                    M[p, r] = Rip;
//                    M[r, q] = Riq;
//                    M[q, r] = Riq;
//                }
//            }
//        }

//        double[] eig = new double[n];
//        for (int i = 0; i < n; i++)
//            eig[i] = M[i, i];

//        return eig;
//    }

//    void GenerateEllipsoidMesh(float a, float b, float c)
//    {
//        Vector3[] vertices = new Vector3[(longitudeSegments + 1) * (latitudeSegments + 1)];
//        Vector3[] normals = new Vector3[vertices.Length];
//        Vector2[] uv = new Vector2[vertices.Length];
//        int[] triangles = new int[longitudeSegments * latitudeSegments * 6];

//        int vert = 0, tri = 0;
//        for (int lat = 0; lat <= latitudeSegments; lat++)
//        {
//            float theta = Mathf.PI * lat / latitudeSegments;
//            float sinTheta = Mathf.Sin(theta);
//            float cosTheta = Mathf.Cos(theta);

//            for (int lon = 0; lon <= longitudeSegments; lon++)
//            {
//                float phi = 2f * Mathf.PI * lon / longitudeSegments;
//                float sinPhi = Mathf.Sin(phi);
//                float cosPhi = Mathf.Cos(phi);

//                float x = a * sinTheta * cosPhi;
//                float y = b * cosTheta;
//                float z = c * sinTheta * sinPhi;

//                vertices[vert] = new Vector3(x, y, z);
//                normals[vert] = vertices[vert].normalized;
//                uv[vert] = new Vector2((float)lon / longitudeSegments, (float)lat / latitudeSegments);

//                if (lat < latitudeSegments && lon < longitudeSegments)
//                {
//                    int current = vert;
//                    int next = current + longitudeSegments + 1;

//                    triangles[tri++] = current;
//                    triangles[tri++] = next;
//                    triangles[tri++] = current + 1;

//                    triangles[tri++] = current + 1;
//                    triangles[tri++] = next;
//                    triangles[tri++] = next + 1;
//                }

//                vert++;
//            }
//        }

//        mesh.Clear();
//        mesh.vertices = vertices;
//        mesh.normals = normals;
//        mesh.uv = uv;
//        mesh.triangles = triangles;
//        mesh.RecalculateBounds();
//    }
//}

//using System;
//using UnityEditor;
//using UnityEngine;

//[ExecuteAlways]
//[RequireComponent(typeof(MeshFilter), typeof(MeshRenderer))]
//public class SingularValuesGenerator : MonoBehaviour
//{
//    [Header("Real Robot Angle Source")]
//    public MapRealRobot mapRealRobot;

//    [Header("Use GameObject Joint Source")]
//    [Tooltip("If enabled, read joint angles from local rotations of specified GameObjects instead of the MapRealRobot source.")]
//    public bool useGameObjectSource = false;

//    [Tooltip("Joint transforms and their corresponding rotation axes (used if 'useGameObjectSource' is true).")]
//    public JointAxisSelection[] joints = new JointAxisSelection[7];

//    [Serializable]
//    public struct JointAxisSelection
//    {
//        public Transform jointTransform;
//        public Axis rotationAxis;
//    }

//    public enum Axis { X, Y, Z }

//    [Header("Joint Angles in Radians (Read Only)")]
//    [SerializeField] private float angle1Rad;
//    [SerializeField] private float angle2Rad;
//    [SerializeField] private float angle3Rad;
//    [SerializeField] private float angle4Rad;
//    [SerializeField] private float angle5Rad;
//    [SerializeField] private float angle6Rad;
//    [SerializeField] private float angle7Rad;

//    [Header("Computed Singular Values (Full Jacobian)")]
//    [SerializeField] private float sigma1;
//    [SerializeField] private float sigma2;
//    [SerializeField] private float sigma3;
//    [SerializeField] private float sigma4;
//    [SerializeField] private float sigma5;
//    [SerializeField] private float sigma6;

//    [Header("Jacobian Matrix (6x7)")]
//    [SerializeField] private string[] jacobianValues = new string[6];

//    [Header("Mesh Resolution")]
//    [Tooltip("Overall scaling factor for the manipulability ellipsoid")]
//    public float sizeFactor = 1.0f;
//    public int longitudeSegments = 24;
//    public int latitudeSegments = 16;

//    private MeshFilter meshFilter;
//    private Mesh mesh;

//    void Start()
//    {
//        meshFilter = GetComponent<MeshFilter>();
//        mesh = new Mesh();
//        meshFilter.mesh = mesh;
//        GenerateSpheroid();
//    }

//    void Update()
//    {
//        GenerateSpheroid();
//    }

//    void GenerateSpheroid()
//    {
//        float[] q = new float[7];

//        if (useGameObjectSource)
//        {
//            if (joints == null || joints.Length < 7)
//            {
//                Debug.LogWarning("Please assign 7 joint transforms in the 'joints' array.");
//                return;
//            }

//            for (int i = 0; i < 7; i++)
//            {
//                if (joints[i].jointTransform == null)
//                {
//                    Debug.LogWarning($"Joint {i + 1} transform not assigned!");
//                    return;
//                }

//                // Use TransformUtils to match the Inspector rotation
//                Vector3 euler = TransformUtils.GetInspectorRotation(joints[i].jointTransform);
//                float deg = 0f;

//                switch (joints[i].rotationAxis)
//                {
//                    case Axis.X: deg = euler.x; break;
//                    case Axis.Y: deg = euler.y; break;
//                    case Axis.Z: deg = euler.z; break;
//                }

//                q[i] = Mathf.Deg2Rad * deg;
//            }
//        }
//        else
//        {
//            if (mapRealRobot == null)
//            {
//                Debug.LogWarning("MapRealRobot reference is missing!");
//                return;
//            }

//            q[0] = Mathf.Deg2Rad * mapRealRobot.Angle1;
//            q[1] = Mathf.Deg2Rad * mapRealRobot.Angle2;
//            q[2] = Mathf.Deg2Rad * mapRealRobot.Angle3;
//            q[3] = Mathf.Deg2Rad * mapRealRobot.Angle4;
//            q[4] = Mathf.Deg2Rad * mapRealRobot.Angle5;
//            q[5] = Mathf.Deg2Rad * mapRealRobot.Angle6;
//            q[6] = Mathf.Deg2Rad * mapRealRobot.Angle7;
//        }

//        // Update inspector fields
//        angle1Rad = q[0];
//        angle2Rad = q[1];
//        angle3Rad = q[2];
//        angle4Rad = q[3];
//        angle5Rad = q[4];
//        angle6Rad = q[5];
//        angle7Rad = q[6];

//        double[,] J = GetJacobian(q);

//        // Display Jacobian matrix
//        for (int r = 0; r < 6; r++)
//        {
//            string row = "";
//            for (int c = 0; c < 7; c++)
//                row += $"{J[r, c]:F4}\t";
//            jacobianValues[r] = row;
//        }

//        double[] singularValues = SVD_SingularValuesFull(J);

//        sigma1 = (float)singularValues[0];
//        sigma2 = (float)singularValues[1];
//        sigma3 = (float)singularValues[2];
//        sigma4 = (float)singularValues[3];
//        sigma5 = (float)singularValues[4];
//        sigma6 = (float)singularValues[5];

//        // Generate ellipsoid mesh using top 3 singular values (linear velocity)
//        GenerateEllipsoidMesh(sigma4 * sizeFactor, sigma5 * sizeFactor, sigma6 * sizeFactor);
//    }

//    // ---------------------------
//    // Existing mathematical parts
//    // ---------------------------

//    double[,] GetJacobian(float[] jointAngles)
//    {
//        double[,] dh = {
//            {0, 0.333, 0, jointAngles[0]},
//            {0, 0, -Math.PI/2, jointAngles[1]},
//            {0, 0.316, Math.PI/2, jointAngles[2]},
//            {0.0825, 0, Math.PI/2, jointAngles[3]},
//            {-0.0825, 0.384, -Math.PI/2, jointAngles[4]},
//            {0, 0, Math.PI/2, jointAngles[5]},
//            {0.088, 0, Math.PI/2, jointAngles[6]},
//            {0, 0.107, 0, 0},
//            {0, 0, 0, -Math.PI/4},
//            {0.0, 0.1034, 0, 0}
//        };

//        double[,] T_EE = Matrix4x4Identity();
//        for (int i = 0; i < 10; i++)
//            T_EE = MatrixMultiply(T_EE, GetTFMat(i, dh));

//        double[,] J = new double[6, 10];
//        double[,] T = Matrix4x4Identity();

//        for (int i = 0; i < 10; i++)
//        {
//            T = MatrixMultiply(T, GetTFMat(i, dh));

//            double[] p = Subtract(GetColumn(T_EE, 3), GetColumn(T, 3));
//            double[] z = GetColumn(T, 2);

//            double[] cross = Cross(z, p);
//            for (int r = 0; r < 3; r++)
//            {
//                J[r, i] = cross[r];
//                J[r + 3, i] = z[r];
//            }
//        }

//        double[,] J7 = new double[6, 7];
//        for (int r = 0; r < 6; r++)
//            for (int c = 0; c < 7; c++)
//                J7[r, c] = J[r, c];

//        return J7;
//    }

//    double[,] GetTFMat(int i, double[,] dh)
//    {
//        double a = dh[i, 0];
//        double d = dh[i, 1];
//        double alpha = dh[i, 2];
//        double theta = dh[i, 3];

//        return new double[4, 4]
//        {
//            {Math.Cos(theta), -Math.Sin(theta), 0, a},
//            {Math.Sin(theta)*Math.Cos(alpha), Math.Cos(theta)*Math.Cos(alpha), -Math.Sin(alpha), -Math.Sin(alpha)*d},
//            {Math.Sin(theta)*Math.Sin(alpha), Math.Cos(theta)*Math.Sin(alpha), Math.Cos(alpha), Math.Cos(alpha)*d},
//            {0,0,0,1}
//        };
//    }

//    double[,] Matrix4x4Identity()
//    {
//        double[,] I = new double[4, 4];
//        for (int i = 0; i < 4; i++) I[i, i] = 1;
//        return I;
//    }

//    double[,] MatrixMultiply(double[,] A, double[,] B)
//    {
//        double[,] C = new double[4, 4];
//        for (int i = 0; i < 4; i++)
//            for (int j = 0; j < 4; j++)
//                for (int k = 0; k < 4; k++)
//                    C[i, j] += A[i, k] * B[k, j];
//        return C;
//    }

//    double[] GetColumn(double[,] M, int col)
//    {
//        return new double[] { M[0, col], M[1, col], M[2, col] };
//    }

//    double[] Subtract(double[] a, double[] b)
//    {
//        return new double[] { a[0] - b[0], a[1] - b[1], a[2] - b[2] };
//    }

//    double[] Cross(double[] a, double[] b)
//    {
//        return new double[]
//        {
//            a[1]*b[2]-a[2]*b[1],
//            a[2]*b[0]-a[0]*b[2],
//            a[0]*b[1]-a[1]*b[0]
//        };
//    }

//    double[] SVD_SingularValuesFull(double[,] J)
//    {
//        double[,] JJt = new double[6, 6];
//        for (int i = 0; i < 6; i++)
//            for (int j = 0; j < 6; j++)
//                for (int k = 0; k < 7; k++)
//                    JJt[i, j] += J[i, k] * J[j, k];

//        double[] eigenValues = JacobiEigenvalues(JJt, 1e-10, 100);

//        double[] s = new double[6];
//        for (int i = 0; i < 6; i++)
//            s[i] = Math.Sqrt(Math.Max(eigenValues[i], 0));

//        Array.Sort(s);
//        Array.Reverse(s);
//        return s;
//    }

//    double[] JacobiEigenvalues(double[,] A, double tol, int maxIter)
//    {
//        double[,] M = (double[,])A.Clone();
//        int n = 6;

//        for (int iter = 0; iter < maxIter; iter++)
//        {
//            int p = 0, q = 1;
//            double max = 0;
//            for (int i = 0; i < n; i++)
//                for (int j = i + 1; j < n; j++)
//                    if (Math.Abs(M[i, j]) > max)
//                    {
//                        max = Math.Abs(M[i, j]);
//                        p = i; q = j;
//                    }

//            if (max < tol) break;

//            double theta = 0.5 * Math.Atan2(2 * M[p, q], M[q, q] - M[p, p]);
//            double c = Math.Cos(theta);
//            double s = Math.Sin(theta);

//            double Mpp = c * c * M[p, p] - 2 * s * c * M[p, q] + s * s * M[q, q];
//            double Mqq = s * s * M[p, p] + 2 * s * c * M[p, q] + c * c * M[q, q];

//            M[p, p] = Mpp;
//            M[q, q] = Mqq;
//            M[p, q] = 0;
//            M[q, p] = 0;

//            for (int r = 0; r < n; r++)
//            {
//                if (r != p && r != q)
//                {
//                    double Rip = c * M[r, p] - s * M[r, q];
//                    double Riq = s * M[r, p] + c * M[r, q];
//                    M[r, p] = Rip;
//                    M[p, r] = Rip;
//                    M[r, q] = Riq;
//                    M[q, r] = Riq;
//                }
//            }
//        }

//        double[] eig = new double[n];
//        for (int i = 0; i < n; i++)
//            eig[i] = M[i, i];

//        return eig;
//    }

//    void GenerateEllipsoidMesh(float a, float b, float c)
//    {
//        Vector3[] vertices = new Vector3[(longitudeSegments + 1) * (latitudeSegments + 1)];
//        Vector3[] normals = new Vector3[vertices.Length];
//        Vector2[] uv = new Vector2[vertices.Length];
//        int[] triangles = new int[longitudeSegments * latitudeSegments * 6];

//        int vert = 0, tri = 0;
//        for (int lat = 0; lat <= latitudeSegments; lat++)
//        {
//            float theta = Mathf.PI * lat / latitudeSegments;
//            float sinTheta = Mathf.Sin(theta);
//            float cosTheta = Mathf.Cos(theta);

//            for (int lon = 0; lon <= longitudeSegments; lon++)
//            {
//                float phi = 2f * Mathf.PI * lon / longitudeSegments;
//                float sinPhi = Mathf.Sin(phi);
//                float cosPhi = Mathf.Cos(phi);

//                float x = a * sinTheta * cosPhi;
//                float y = b * cosTheta;
//                float z = c * sinTheta * sinPhi;

//                vertices[vert] = new Vector3(x, y, z);
//                normals[vert] = vertices[vert].normalized;
//                uv[vert] = new Vector2((float)lon / longitudeSegments, (float)lat / latitudeSegments);

//                if (lat < latitudeSegments && lon < longitudeSegments)
//                {
//                    int current = vert;
//                    int next = current + longitudeSegments + 1;

//                    triangles[tri++] = current;
//                    triangles[tri++] = next;
//                    triangles[tri++] = current + 1;

//                    triangles[tri++] = current + 1;
//                    triangles[tri++] = next;
//                    triangles[tri++] = next + 1;
//                }

//                vert++;
//            }
//        }

//        mesh.Clear();
//        mesh.vertices = vertices;
//        mesh.normals = normals;
//        mesh.uv = uv;
//        mesh.triangles = triangles;
//        mesh.RecalculateBounds();
//    }
//}


//using System;
//using UnityEditor;
//using UnityEngine;

//[ExecuteAlways]
//public class SingularValuesCalculator : MonoBehaviour
//{
//    [Header("Real Robot Angle Source")]
//    public MapRealRobot mapRealRobot;

//    [Header("Use GameObject Joint Source")]
//    [Tooltip("If enabled, read joint angles from local rotations of specified GameObjects instead of the MapRealRobot source.")]
//    public bool useGameObjectSource = false;

//    [Tooltip("Joint transforms and their corresponding rotation axes (used if 'useGameObjectSource' is true).")]
//    public JointAxisSelection[] joints = new JointAxisSelection[7];

//    [Serializable]
//    public struct JointAxisSelection
//    {
//        public Transform jointTransform;
//        public Axis rotationAxis;
//    }

//    public enum Axis { X, Y, Z }

//    [Header("Joint Angles in Radians (Read Only)")]
//    [SerializeField] private float[] jointAngles = new float[7];

//    [Header("Computed Singular Values (Full Jacobian)")]
//    [SerializeField] private float[] singularValues = new float[6];

//    [Header("Jacobian Matrix (6x7)")]
//    [SerializeField] private string[] jacobianValues = new string[6];

//    public float[] JointAngles => jointAngles;
//    public float[] SingularValues => singularValues;
//    public string[] JacobianRows => jacobianValues;

//    void Update()
//    {
//        ComputeSingularValues();
//    }

//    public void ComputeSingularValues()
//    {
//        float[] q = ReadJointAngles();

//        if (q == null)
//            return;

//        double[,] J = GetJacobian(q);

//        // Display Jacobian matrix
//        for (int r = 0; r < 6; r++)
//        {
//            string row = "";
//            for (int c = 0; c < 7; c++)
//                row += $"{J[r, c]:F4}\t";
//            jacobianValues[r] = row;
//        }

//        double[] s = SVD_SingularValuesFull(J);

//        for (int i = 0; i < 6; i++)
//            singularValues[i] = (float)s[i];
//    }

//    float[] ReadJointAngles()
//    {
//        float[] q = new float[7];

//        if (useGameObjectSource)
//        {
//            if (joints == null || joints.Length < 7)
//            {
//                Debug.LogWarning("Please assign 7 joint transforms in the 'joints' array.");
//                return null;
//            }

//            for (int i = 0; i < 7; i++)
//            {
//                if (joints[i].jointTransform == null)
//                {
//                    Debug.LogWarning($"Joint {i + 1} transform not assigned!");
//                    return null;
//                }

//                // Use TransformUtils to match the Inspector rotation
//                Vector3 euler = TransformUtils.GetInspectorRotation(joints[i].jointTransform);
//                float deg = 0f;

//                switch (joints[i].rotationAxis)
//                {
//                    case Axis.X: deg = euler.x; break;
//                    case Axis.Y: deg = euler.y; break;
//                    case Axis.Z: deg = euler.z; break;
//                }

//                q[i] = Mathf.Deg2Rad * deg;
//            }
//        }
//        else
//        {
//            if (mapRealRobot == null)
//            {
//                Debug.LogWarning("MapRealRobot reference is missing!");
//                return null;
//            }

//            q[0] = Mathf.Deg2Rad * mapRealRobot.Angle1;
//            q[1] = Mathf.Deg2Rad * mapRealRobot.Angle2;
//            q[2] = Mathf.Deg2Rad * mapRealRobot.Angle3;
//            q[3] = Mathf.Deg2Rad * mapRealRobot.Angle4;
//            q[4] = Mathf.Deg2Rad * mapRealRobot.Angle5;
//            q[5] = Mathf.Deg2Rad * mapRealRobot.Angle6;
//            q[6] = Mathf.Deg2Rad * mapRealRobot.Angle7;
//        }

//        jointAngles = q;
//        return q;
//    }

//    // ---------------------------
//    // Mathematical Computations
//    // ---------------------------

//    double[,] GetJacobian(float[] jointAngles)
//    {
//        double[,] dh = {
//            {0, 0.333, 0, jointAngles[0]},
//            {0, 0, -Math.PI/2, jointAngles[1]},
//            {0, 0.316, Math.PI/2, jointAngles[2]},
//            {0.0825, 0, Math.PI/2, jointAngles[3]},
//            {-0.0825, 0.384, -Math.PI/2, jointAngles[4]},
//            {0, 0, Math.PI/2, jointAngles[5]},
//            {0.088, 0, Math.PI/2, jointAngles[6]},
//            {0, 0.107, 0, 0},
//            {0, 0, 0, -Math.PI/4},
//            {0.0, 0.1034, 0, 0}
//        };

//        double[,] T_EE = Matrix4x4Identity();
//        for (int i = 0; i < 10; i++)
//            T_EE = MatrixMultiply(T_EE, GetTFMat(i, dh));

//        double[,] J = new double[6, 10];
//        double[,] T = Matrix4x4Identity();

//        for (int i = 0; i < 10; i++)
//        {
//            T = MatrixMultiply(T, GetTFMat(i, dh));

//            double[] p = Subtract(GetColumn(T_EE, 3), GetColumn(T, 3));
//            double[] z = GetColumn(T, 2);

//            double[] cross = Cross(z, p);
//            for (int r = 0; r < 3; r++)
//            {
//                J[r, i] = cross[r];
//                J[r + 3, i] = z[r];
//            }
//        }

//        double[,] J7 = new double[6, 7];
//        for (int r = 0; r < 6; r++)
//            for (int c = 0; c < 7; c++)
//                J7[r, c] = J[r, c];

//        return J7;
//    }

//    double[,] GetTFMat(int i, double[,] dh)
//    {
//        double a = dh[i, 0];
//        double d = dh[i, 1];
//        double alpha = dh[i, 2];
//        double theta = dh[i, 3];

//        return new double[4, 4]
//        {
//            {Math.Cos(theta), -Math.Sin(theta), 0, a},
//            {Math.Sin(theta)*Math.Cos(alpha), Math.Cos(theta)*Math.Cos(alpha), -Math.Sin(alpha), -Math.Sin(alpha)*d},
//            {Math.Sin(theta)*Math.Sin(alpha), Math.Cos(theta)*Math.Sin(alpha), Math.Cos(alpha), Math.Cos(alpha)*d},
//            {0,0,0,1}
//        };
//    }

//    double[,] Matrix4x4Identity()
//    {
//        double[,] I = new double[4, 4];
//        for (int i = 0; i < 4; i++) I[i, i] = 1;
//        return I;
//    }

//    double[,] MatrixMultiply(double[,] A, double[,] B)
//    {
//        double[,] C = new double[4, 4];
//        for (int i = 0; i < 4; i++)
//            for (int j = 0; j < 4; j++)
//                for (int k = 0; k < 4; k++)
//                    C[i, j] += A[i, k] * B[k, j];
//        return C;
//    }

//    double[] GetColumn(double[,] M, int col)
//    {
//        return new double[] { M[0, col], M[1, col], M[2, col] };
//    }

//    double[] Subtract(double[] a, double[] b)
//    {
//        return new double[] { a[0] - b[0], a[1] - b[1], a[2] - b[2] };
//    }

//    double[] Cross(double[] a, double[] b)
//    {
//        return new double[]
//        {
//            a[1]*b[2]-a[2]*b[1],
//            a[2]*b[0]-a[0]*b[2],
//            a[0]*b[1]-a[1]*b[0]
//        };
//    }

//    double[] SVD_SingularValuesFull(double[,] J)
//    {
//        double[,] JJt = new double[6, 6];
//        for (int i = 0; i < 6; i++)
//            for (int j = 0; j < 6; j++)
//                for (int k = 0; k < 7; k++)
//                    JJt[i, j] += J[i, k] * J[j, k];

//        double[] eigenValues = JacobiEigenvalues(JJt, 1e-10, 100);

//        double[] s = new double[6];
//        for (int i = 0; i < 6; i++)
//            s[i] = Math.Sqrt(Math.Max(eigenValues[i], 0));

//        Array.Sort(s);
//        Array.Reverse(s);
//        return s;
//    }

//    double[] JacobiEigenvalues(double[,] A, double tol, int maxIter)
//    {
//        double[,] M = (double[,])A.Clone();
//        int n = 6;

//        for (int iter = 0; iter < maxIter; iter++)
//        {
//            int p = 0, q = 1;
//            double max = 0;
//            for (int i = 0; i < n; i++)
//                for (int j = i + 1; j < n; j++)
//                    if (Math.Abs(M[i, j]) > max)
//                    {
//                        max = Math.Abs(M[i, j]);
//                        p = i; q = j;
//                    }

//            if (max < tol) break;

//            double theta = 0.5 * Math.Atan2(2 * M[p, q], M[q, q] - M[p, p]);
//            double c = Math.Cos(theta);
//            double s = Math.Sin(theta);

//            double Mpp = c * c * M[p, p] - 2 * s * c * M[p, q] + s * s * M[q, q];
//            double Mqq = s * s * M[p, p] + 2 * s * c * M[p, q] + c * c * M[q, q];

//            M[p, p] = Mpp;
//            M[q, q] = Mqq;
//            M[p, q] = 0;
//            M[q, p] = 0;

//            for (int r = 0; r < n; r++)
//            {
//                if (r != p && r != q)
//                {
//                    double Rip = c * M[r, p] - s * M[r, q];
//                    double Riq = s * M[r, p] + c * M[r, q];
//                    M[r, p] = Rip;
//                    M[p, r] = Rip;
//                    M[r, q] = Riq;
//                    M[q, r] = Riq;
//                }
//            }
//        }

//        double[] eig = new double[n];
//        for (int i = 0; i < n; i++)
//            eig[i] = M[i, i];

//        return eig;
//    }
//}


using System;
using System.Linq;
using UnityEngine;

[ExecuteAlways]
[RequireComponent(typeof(MeshFilter), typeof(MeshRenderer))]
public class SingularValuesCalculator : MonoBehaviour
{
    [Header("Real Robot Angle Source")]
    public MapRealRobot mapRealRobot;

    [Header("Use GameObject Joint Source")]
    [Tooltip("If enabled, read joint angles from local rotations of specified GameObjects instead of the MapRealRobot source.")]
    public bool useGameObjectSource = false;

    [Tooltip("Joint transforms and their corresponding rotation axes (used if 'useGameObjectSource' is true).")]
    public JointAxisSelection[] joints = new JointAxisSelection[7];

    [Serializable]
    public struct JointAxisSelection
    {
        public Transform jointTransform;
        public Axis rotationAxis;
    }

    public enum Axis { X, Y, Z }

    [Header("Joint Angles in Radians (Read Only)")]
    [SerializeField] private float[] jointAngles = new float[7];
    [Header("Jacobian Matrix (6x7)")]
    [SerializeField] private string[] jacobianValues = new string[6];
    [Header("Computed Singular Values (Full Jacobian)")]
    [SerializeField] private double[] singularValues = new double[6];

    public float[] JointAngles => jointAngles;
    public float[] SingularValues => singularValues.Select(x => (float)x).ToArray();
    public string[] JacobianRows => jacobianValues;

    void Update()
    {
        if (useGameObjectSource)
        {
            if (joints == null || joints.Length < 7)
            {
                Debug.LogWarning("Please assign 7 joint transforms in the 'joints' array.");
                return;
            }

            for (int i = 0; i < 7; i++)
            {
                if (joints[i].jointTransform == null)
                {
                    Debug.LogWarning($"Joint {i + 1} transform not assigned!");
                    return;
                }

                // Read the joint's local rotation
                Vector3 euler = joints[i].jointTransform.localEulerAngles;

                // Convert Unity's 0-360 degree representation to -180 to 180 degrees
                euler.x = Mathf.DeltaAngle(0f, euler.x);
                euler.y = Mathf.DeltaAngle(0f, euler.y);
                euler.z = Mathf.DeltaAngle(0f, euler.z);

                float deg = 0f;

                switch (joints[i].rotationAxis)
                {
                    case Axis.X: deg = euler.x; break;
                    case Axis.Y: deg = euler.y; break;
                    case Axis.Z: deg = euler.z; break;
                }

                jointAngles[i] = Mathf.Deg2Rad * deg;

                // Flip sign for elements 1,3,4,6,7 (1-based) → indices 0,2,3,5,6
                if (i == 0 || i == 2 || i == 3 || i == 5 || i == 6)
                {
                    jointAngles[i] = -jointAngles[i];
                }

            }
        }
        else
        {
            if (mapRealRobot == null)
            {
                Debug.LogWarning("MapRealRobot reference is missing!");
                return;
            }

            jointAngles[0] = Mathf.Deg2Rad * mapRealRobot.Angle1;
            jointAngles[1] = Mathf.Deg2Rad * mapRealRobot.Angle2;
            jointAngles[2] = Mathf.Deg2Rad * mapRealRobot.Angle3;
            jointAngles[3] = Mathf.Deg2Rad * mapRealRobot.Angle4;
            jointAngles[4] = Mathf.Deg2Rad * mapRealRobot.Angle5;
            jointAngles[5] = Mathf.Deg2Rad * mapRealRobot.Angle6;
            jointAngles[6] = Mathf.Deg2Rad * mapRealRobot.Angle7;
        }

        double[,] J = GetJacobian(jointAngles);

        // Display Jacobian matrix
        for (int r = 0; r < 6; r++)
        {
            string row = "";
            for (int c = 0; c < 7; c++)
                row += $"{J[r, c]:F4}\t";
            jacobianValues[r] = row;
        }

        singularValues = SVD_SingularValuesFull(J);
    }

    public Vector3 GetFKPosition(float[] jointAngles)
    {
        double[,] dh = {
        {0, 0.333, 0, jointAngles[0]},
        {0, 0, -Math.PI/2, jointAngles[1]},
        {0, 0.316, Math.PI/2, jointAngles[2]},
        {0.0825, 0, Math.PI/2, jointAngles[3]},
        {-0.0825, 0.384, -Math.PI/2, jointAngles[4]},
        {0, 0, Math.PI/2, jointAngles[5]},
        {0.088, 0, Math.PI/2, jointAngles[6]},
        {0, 0.107, 0, 0},
        {0, 0, 0, -Math.PI/4},
        {0.0, 0.1034, 0, 0}
    };

        double[,] T = Matrix4x4Identity();

        for (int i = 0; i < 10; i++)
        {
            T = MatrixMultiply(T, GetTFMat(i, dh));
        }

        return new Vector3(
            (float)T[0, 3],
            (float)T[1, 3],
            (float)T[2, 3]
        );
    }
    public double[,] GetJacobian(float[] jointAngles)
    {
        double[,] dh = {
            {0, 0.333, 0, jointAngles[0]},
            {0, 0, -Math.PI/2, jointAngles[1]},
            {0, 0.316, Math.PI/2, jointAngles[2]},
            {0.0825, 0, Math.PI/2, jointAngles[3]},
            {-0.0825, 0.384, -Math.PI/2, jointAngles[4]},
            {0, 0, Math.PI/2, jointAngles[5]},
            {0.088, 0, Math.PI/2, jointAngles[6]},
            {0, 0.107, 0, 0},
            {0, 0, 0, -Math.PI/4},
            {0.0, 0.1034, 0, 0}
        };

        double[,] T_EE = Matrix4x4Identity();
        for (int i = 0; i < 10; i++)
            T_EE = MatrixMultiply(T_EE, GetTFMat(i, dh));

        double[,] J = new double[6, 10];
        double[,] T = Matrix4x4Identity();

        for (int i = 0; i < 10; i++)
        {
            T = MatrixMultiply(T, GetTFMat(i, dh));

            double[] p = Subtract(GetColumn(T_EE, 3), GetColumn(T, 3));
            double[] z = GetColumn(T, 2);

            double[] cross = Cross(z, p);
            for (int r = 0; r < 3; r++)
            {
                J[r, i] = cross[r];
                J[r + 3, i] = z[r];
            }
        }

        double[,] J7 = new double[6, 7];
        for (int r = 0; r < 6; r++)
            for (int c = 0; c < 7; c++)
                J7[r, c] = J[r, c];

        return J7;
    }

    double[,] GetTFMat(int i, double[,] dh)
    {
        double a = dh[i, 0];
        double d = dh[i, 1];
        double alpha = dh[i, 2];
        double theta = dh[i, 3];

        return new double[4, 4]
        {
            {Math.Cos(theta), -Math.Sin(theta), 0, a},
            {Math.Sin(theta)*Math.Cos(alpha), Math.Cos(theta)*Math.Cos(alpha), -Math.Sin(alpha), -Math.Sin(alpha)*d},
            {Math.Sin(theta)*Math.Sin(alpha), Math.Cos(theta)*Math.Sin(alpha), Math.Cos(alpha), Math.Cos(alpha)*d},
            {0,0,0,1}
        };
    }

    double[,] Matrix4x4Identity()
    {
        double[,] I = new double[4, 4];
        for (int i = 0; i < 4; i++) I[i, i] = 1;
        return I;
    }

    double[,] MatrixMultiply(double[,] A, double[,] B)
    {
        double[,] C = new double[4, 4];
        for (int i = 0; i < 4; i++)
            for (int j = 0; j < 4; j++)
                for (int k = 0; k < 4; k++)
                    C[i, j] += A[i, k] * B[k, j];
        return C;
    }

    double[] GetColumn(double[,] M, int col)
    {
        return new double[] { M[0, col], M[1, col], M[2, col] };
    }

    double[] Subtract(double[] a, double[] b)
    {
        return new double[] { a[0] - b[0], a[1] - b[1], a[2] - b[2] };
    }

    double[] Cross(double[] a, double[] b)
    {
        return new double[]
        {
            a[1]*b[2]-a[2]*b[1],
            a[2]*b[0]-a[0]*b[2],
            a[0]*b[1]-a[1]*b[0]
        };
    }

    double[] SVD_SingularValuesFull(double[,] J)
    {
        double[,] JJt = new double[6, 6];
        for (int i = 0; i < 6; i++)
            for (int j = 0; j < 6; j++)
                for (int k = 0; k < 7; k++)
                    JJt[i, j] += J[i, k] * J[j, k];

        double[] eigenValues = JacobiEigenvalues(JJt, 1e-10, 100);

        double[] s = new double[6];
        for (int i = 0; i < 6; i++)
            s[i] = Math.Sqrt(Math.Max(eigenValues[i], 0));

        Array.Sort(s);
        Array.Reverse(s);
        return s;
    }

    double[] JacobiEigenvalues(double[,] A, double tol, int maxIter)
    {
        double[,] M = (double[,])A.Clone();
        int n = 6;

        for (int iter = 0; iter < maxIter; iter++)
        {
            int p = 0, q = 1;
            double max = 0;
            for (int i = 0; i < n; i++)
                for (int j = i + 1; j < n; j++)
                    if (Math.Abs(M[i, j]) > max)
                    {
                        max = Math.Abs(M[i, j]);
                        p = i; q = j;
                    }

            if (max < tol) break;

            double theta = 0.5 * Math.Atan2(2 * M[p, q], M[q, q] - M[p, p]);
            double c = Math.Cos(theta);
            double s = Math.Sin(theta);

            double Mpp = c * c * M[p, p] - 2 * s * c * M[p, q] + s * s * M[q, q];
            double Mqq = s * s * M[p, p] + 2 * s * c * M[p, q] + c * c * M[q, q];

            M[p, p] = Mpp;
            M[q, q] = Mqq;
            M[p, q] = 0;
            M[q, p] = 0;

            for (int r = 0; r < n; r++)
            {
                if (r != p && r != q)
                {
                    double Rip = c * M[r, p] - s * M[r, q];
                    double Riq = s * M[r, p] + c * M[r, q];
                    M[r, p] = Rip;
                    M[p, r] = Rip;
                    M[r, q] = Riq;
                    M[q, r] = Riq;
                }
            }
        }

        double[] eig = new double[n];
        for (int i = 0; i < n; i++)
            eig[i] = M[i, i];

        return eig;
    }
}