#pragma warning disable CA1416 // only started on Windows (Start checks)
using System;
using System.Collections.Generic;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Threading;
using Microsoft.Extensions.Logging;
using Singularity.Karaoke.Dance;

namespace Singularity.Services.Karaoke.Dance;

/// <summary>
/// The Kinect V2's body tracking, through the Kinect runtime the user installed (Kinect20.dll, loaded only when dancers
/// are switched on; nothing of Microsoft's ships with Singularity). Reads joints only: the camera and depth pictures are
/// never requested. A thread of its own asks for the newest frame, so a slow screen never delays a dancer's timing.
/// The interfaces below list a method for every slot up to the last one used, because COM calls go by position.
/// </summary>
public sealed class KinectBodySource : IBodySource
{
    /// <summary>The most people the Kinect V2 follows at once.</summary>
    public const int MaxBodies = 6;

    /// <summary>Waking the sensor took 7.5 s here; only after this long does "not found" show.</summary>
    private const int SensorStartMs = 15_000;

    private readonly ILogger<KinectBodySource> _logger;
    private readonly object _sync = new();
    private CancellationTokenSource? _stop;
    private Thread? _thread;
    private volatile BodySourceState _state = BodySourceState.Off;

    public KinectBodySource(ILogger<KinectBodySource> logger) => _logger = logger;

    public BodySourceState State => _state;
    public event Action<IReadOnlyList<Body>>? BodiesSeen;

    public void Start()
    {
        lock (_sync)
        {
            if (_stop is not null) return;
            if (!OperatingSystem.IsWindows())
            {
                _state = BodySourceState.NotInstalled;
                return;
            }
            _stop = new CancellationTokenSource();
            _state = BodySourceState.Starting;
            var token = _stop.Token;
            var previous = _thread;
            _thread = new Thread(() =>
            {
                previous?.Join(); // there is one sensor: the last run's Close mustn't come after this run's Open
                previous = null;
                if (!token.IsCancellationRequested) Run(token);
            }) { IsBackground = true, Name = "Kinect bodies", Priority = ThreadPriority.AboveNormal };
            _thread.Start();
        }
    }

    public void Stop()
    {
        lock (_sync)
        {
            _stop?.Cancel(); // the thread closes the sensor itself; not disposed, as the thread still reads the token
            _stop = null;
            _state = BodySourceState.Off;
        }
    }

    public void Dispose() => Stop();

    private void SetState(BodySourceState state, CancellationToken token)
    {
        lock (_sync)
            if (!token.IsCancellationRequested) _state = state;
    }

    private void Run(CancellationToken token)
    {
        IKinectSensor? sensor = null;
        IBodyFrameSource? source = null;
        IBodyFrameReader? reader = null;
        var bodies = new IntPtr[MaxBodies];
        try
        {
            Check(GetDefaultKinectSensor(out sensor));
            Check(sensor.Open());
            Check(sensor.get_BodyFrameSource(out source));
            Check(source.OpenReader(out reader));
            _logger.LogInformation("Kinect: opened for body tracking");

            var joints = new KinectJoint[Body.JointCount];
            long opened = Environment.TickCount64, lastFrame = opened;
            while (!token.IsCancellationRequested)
            {
                if (reader.AcquireLatestFrame(out var frame) < 0 || frame is null)
                {
                    // No new frame yet (30 a second), or no sensor: unplugged, or still starting.
                    long now = Environment.TickCount64;
                    if (now - lastFrame > 3000)
                        SetState(sensor.get_IsAvailable(out var available) >= 0 && available != 0 ? BodySourceState.Starting
                            : now - opened > SensorStartMs ? BodySourceState.NoSensor : BodySourceState.Starting, token);
                    Thread.Sleep(4);
                    continue;
                }

                var seen = new List<Body>(MaxBodies);
                try
                {
                    if (frame.GetAndRefreshBodyData(MaxBodies, bodies) >= 0)
                        foreach (var pointer in bodies)
                            if (pointer != IntPtr.Zero && Read(pointer, joints) is { } body) seen.Add(body);
                }
                finally
                {
                    Marshal.ReleaseComObject(frame); // until it is let go, no new frame comes
                }
                lastFrame = Environment.TickCount64;
                SetState(BodySourceState.Watching, token);
                if (!token.IsCancellationRequested) BodiesSeen?.Invoke(seen);
            }
        }
        catch (DllNotFoundException)
        {
            _logger.LogInformation("Kinect: the Kinect for Windows runtime 2.0 isn't installed");
            SetState(BodySourceState.NotInstalled, token);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Kinect: body tracking stopped");
            SetState(BodySourceState.Failed, token);
        }
        finally
        {
            foreach (var pointer in bodies)
                if (pointer != IntPtr.Zero) Marshal.Release(pointer);
            if (reader is not null) Marshal.ReleaseComObject(reader);
            if (source is not null) Marshal.ReleaseComObject(source);
            if (sensor is not null)
            {
                sensor.Close();
                Marshal.ReleaseComObject(sensor);
            }
        }
    }

    private static Body? Read(IntPtr pointer, KinectJoint[] joints)
    {
        var body = (IBody)Marshal.GetObjectForIUnknown(pointer);
        try
        {
            if (body.get_IsTracked(out var tracked) < 0 || tracked == 0) return null;
            if (body.get_TrackingId(out var id) < 0 || body.GetJoints((uint)joints.Length, joints) < 0) return null;
            var positions = new Vector3[Body.JointCount];
            var tracking = new JointTracking[Body.JointCount];
            foreach (var j in joints)
            {
                if (j.Type is < 0 or >= Body.JointCount) continue;
                positions[j.Type] = new Vector3(j.X, j.Y, j.Z);
                tracking[j.Type] = (JointTracking)j.Tracking;
            }
            return new Body(id, positions, tracking);
        }
        finally
        {
            Marshal.ReleaseComObject(body);
        }
    }

    private static void Check(int result) => Marshal.ThrowExceptionForHR(result);

    [DllImport("Kinect20.dll", ExactSpelling = true)]
    private static extern int GetDefaultKinectSensor(out IKinectSensor sensor);

    [StructLayout(LayoutKind.Sequential)]
    private struct KinectJoint
    {
        public int Type;
        public float X, Y, Z;
        public int Tracking;
    }

    [ComImport, Guid("3C6EBA94-0DE1-4360-B6D4-653A10794C8B"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IKinectSensor
    {
        void SubscribeIsAvailableChanged();
        void UnsubscribeIsAvailableChanged();
        void GetIsAvailableChangedEventData();
        [PreserveSig] int Open();
        [PreserveSig] int Close();
        [PreserveSig] int get_IsOpen(out byte open);
        [PreserveSig] int get_IsAvailable(out byte available);
        void get_ColorFrameSource();
        void get_DepthFrameSource();
        [PreserveSig] int get_BodyFrameSource(out IBodyFrameSource source);
    }

    [ComImport, Guid("BB94A78A-458C-4608-AC69-34FEAD1E3BAE"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IBodyFrameSource
    {
        void SubscribeFrameCaptured();
        void UnsubscribeFrameCaptured();
        void GetFrameCapturedEventData();
        void get_IsActive();
        void get_BodyCount();
        [PreserveSig] int OpenReader(out IBodyFrameReader reader);
    }

    [ComImport, Guid("45532DF5-A63C-418F-A39F-C567936BC051"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IBodyFrameReader
    {
        void SubscribeFrameArrived();
        void UnsubscribeFrameArrived();
        void GetFrameArrivedEventData();
        [PreserveSig] int AcquireLatestFrame(out IBodyFrame? frame);
    }

    [ComImport, Guid("52884F1F-94D7-4B57-BF87-9226950980D5"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IBodyFrame
    {
        /// <summary>Fills in the bodies; empty places get a new body, which the caller owns and passes in again.</summary>
        [PreserveSig] int GetAndRefreshBodyData(uint capacity, [In, Out, MarshalAs(UnmanagedType.LPArray, SizeParamIndex = 0)] IntPtr[] bodies);
    }

    [ComImport, Guid("46AEF731-98B0-4D18-827B-933758678F4A"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IBody
    {
        [PreserveSig] int GetJoints(uint capacity, [Out, MarshalAs(UnmanagedType.LPArray, SizeParamIndex = 0)] KinectJoint[] joints);
        void GetJointOrientations();
        void get_Engaged();
        void GetExpressionDetectionResults();
        void GetActivityDetectionResults();
        void GetAppearanceDetectionResults();
        void get_HandLeftState();
        void get_HandLeftConfidence();
        void get_HandRightState();
        void get_HandRightConfidence();
        void get_ClippedEdges();
        [PreserveSig] int get_TrackingId(out ulong id);
        [PreserveSig] int get_IsTracked(out byte tracked);
    }
}
