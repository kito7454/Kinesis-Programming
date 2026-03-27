using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Thorlabs.MotionControl.Benchtop.StepperMotorCLI;
using Thorlabs.MotionControl.DeviceManagerCLI;
using Thorlabs.MotionControl.GenericMotorCLI;
using Thorlabs.MotionControl.GenericMotorCLI.ControlParameters;
using Thorlabs.MotionControl.GenericMotorCLI.AdvancedMotor;
using Thorlabs.MotionControl.GenericMotorCLI.Settings;

namespace BSC_Console_net_managed
{
    /// <summary>
    /// High‑level wrapper around a Thorlabs Benchtop stepper motor that supports up to three channels.
    /// Handles connection, polling, homing, moving and clean teardown.
    /// </summary>
    public class BenchtopStepperMotorController : IDisposable
    {
        // Public constants – can be tweaked by the caller
        public const int DefaultPollIntervalMs = 250;
        public const int SettingsTimeoutMs = 5_000;
        public const int DefaultMoveTimeoutMs = 60_000;   // 60 s
        public const int DefaultHomeTimeoutMs = 60_000;   // 60 s

        // Instance fields
        private readonly string _serialNumber;
        private readonly BenchtopStepperMotor _device;
        private readonly Dictionary<int, StepperMotorChannel> _channels = new();
        private bool _disposed;

        /// <summary>
        /// Creates a controller for the motor with the given serial number.
        /// </summary>
        /// <param name="serialNumber">Device serial number (e.g. “70000123”).</param>
        /// <param name="channelNumbers">Which channels to expose – defaults to 1‑3.</param>
        public BenchtopStepperMotorController(string serialNumber, IEnumerable<int>? channelNumbers = null)
        {
            _serialNumber = serialNumber ?? throw new ArgumentNullException(nameof(serialNumber));

            // 1️⃣ Build device list (throws on failure)
            DeviceManagerCLI.BuildDeviceList();

            // 2️⃣ Verify that the serial belongs to a BenchtopStepperMotor
            var available = DeviceManagerCLI.GetDeviceList(BenchtopStepperMotor.DevicePrefix70);
            if (!available.Contains(_serialNumber))
                throw new ArgumentException($"Serial {_serialNumber} not found for a BenchtopStepperMotor.");

            // 3️⃣ Create and connect the device
            _device = BenchtopStepperMotor.CreateBenchtopStepperMotor(_serialNumber)
                      ?? throw new InvalidOperationException($"Could not create motor for {_serialNumber}");

            _device.Connect(_serialNumber);

            // 4️⃣ Build channel dictionary
            var channelsToOpen = channelNumbers?.Distinct().ToArray() ?? new[] { 1, 2, 3 };
            foreach (var chIdx in channelsToOpen)
            {
                var channel = _device.GetChannel((short)chIdx)
                              ?? throw new InvalidOperationException($"Channel {chIdx} not available on {_serialNumber}");
                InitializeChannel(channel);
                _channels.Add(chIdx, channel);
            }
        }

        #region Public API

        /// <summary>
        /// Returns the wrapped <see cref="StepperMotorChannel"/> for the given channel index.
        /// </summary>
        public StepperMotorChannel this[int channelIndex] => _channels[channelIndex];

        /// <summary>
        /// Starts polling on **all** channels.
        /// </summary>
        /// <param name="intervalMs">Polling period in milliseconds.</param>
        public void StartPolling(int intervalMs = DefaultPollIntervalMs)
        {
            foreach (var ch in _channels.Values)
                ch.StartPolling(intervalMs);
        }

        /// <summary>
        /// Stops polling on **all** channels.
        /// </summary>
        public void StopPolling()
        {
            foreach (var ch in _channels.Values)
                ch.StopPolling();
        }

        /// <summary>
        /// Homes all initialized channels (blocking until each homes or times out).
        /// </summary>
        public void HomeAll()
        {
            foreach (var kvp in _channels)
                HomeChannel(kvp.Key);
        }

        /// <summary>
        /// Homes a single channel (blocking).
        /// </summary>
        /// <param name="channelIndex">Channel number (1‑3).</param>
        public void HomeChannel(int channelIndex)
        {
            var ch = GetChannel(channelIndex);
            Console.WriteLine($"Homing channel {channelIndex} …");
            ch.Home(DefaultHomeTimeoutMs);
            // Block until homed – the SDK sets Status.IsHomed after the move completes.
            while (!ch.Status.IsHomed)
                Thread.Sleep(200);
            Console.WriteLine($"Channel {channelIndex} homed.");
        }

        /// <summary>
        /// Moves a channel to an absolute position.
        /// </summary>
        /// <param name="channelIndex">Channel number (1‑3).</param>
        /// <param name="position">Target position in device units (steps).</param>
        /// <param name="velocity">Optional max velocity (device units/s). If null the current value is kept.</param>
        public void MoveTo(int channelIndex, decimal position, decimal? velocity = null)
        {
            var ch = GetChannel(channelIndex);

            if (velocity.HasValue)
            {
                var vel = ch.GetVelocityParams();
                vel.MaxVelocity = velocity.Value;
                ch.SetVelocityParams(vel);
            }

            Console.WriteLine($"Channel {channelIndex}: moving to {position} …");
            ch.MoveTo(position, DefaultMoveTimeoutMs);
            // The call blocks until the move finishes.
            Console.WriteLine($"Channel {channelIndex}: reached {ch.Position}");
        }

        /// <summary>
        /// Returns the current position of a channel (in device units).
        /// </summary>
        public decimal GetPosition(int channelIndex) => GetChannel(channelIndex).Position;

        /// <summary>
        /// Returns true if the given channel reports IsHomed = true.
        /// </summary>
        public bool IsHomed(int channelIndex) => GetChannel(channelIndex).Status.IsHomed;

        /// <summary>
        /// Returns basic device info for the given channel (serial, name, etc.).
        /// </summary>
        public DeviceInfo GetDeviceInfo(int channelIndex) => GetChannel(channelIndex).GetDeviceInfo();

        #endregion

        #region Private helpers

        private void InitializeChannel(StepperMotorChannel channel)
        {
            // Wait until the settings are loaded (required before any property call)
            if (!channel.IsSettingsInitialized())
                channel.WaitForSettingsInitialized(SettingsTimeoutMs);

            // Start polling early – it also fetches the “Enabled” state
            channel.StartPolling(DefaultPollIntervalMs);
            Thread.Sleep(500); // small delay so status is populated

            channel.EnableDevice();
            Thread.Sleep(500); // give the motor time to enable

            // Load the motor configuration (required for real‑world unit conversion)
            channel.LoadMotorConfiguration(channel.DeviceID);
        }

        private StepperMotorChannel GetChannel(int index)
        {
            if (!_channels.TryGetValue(index, out var ch))
                throw new ArgumentOutOfRangeException(nameof(index), $"Channel {index} is not configured.");
            return ch;
        }

        #endregion

        #region IDisposable – guarantees clean disconnect

        public void Dispose()
        {
            if (_disposed) return;

            try
            {
                StopPolling();
                _device?.Disconnect(true);
            }
            catch
            {
                // Swallow – we are disposing anyway
            }

            _disposed = true;
            GC.SuppressFinalize(this);
        }

        ~BenchtopStepperMotorController() => Dispose();

        #endregion
    }
}

//using System;

//using System.Collections.Generic;

//using System.Linq;

//using System.Threading;

//using Thorlabs.MotionControl.Benchtop.StepperMotorCLI;

//using Thorlabs.MotionControl.DeviceManagerCLI;

//using Thorlabs.MotionControl.GenericMotorCLI;

//using Thorlabs.MotionControl.GenericMotorCLI.ControlParameters;

//using Thorlabs.MotionControl.GenericMotorCLI.AdvancedMotor;

//using Thorlabs.MotionControl.GenericMotorCLI.Settings;



//namespace BSC_Console_net_managed

//{

//    class Program

//    {

//        public static void Main(string[] args)

//        {

//            // Get parameters from command line

//            int argc = args.Count();

//            if (argc < 1)

//            {

//                Console.WriteLine("Usage: BSC_Console_net_managed serial_number [position: (0 - 50)] [velocity: (0 - 5)]");

//                Console.ReadKey();

//                return;

//            }



//            // Get the test motor position

//            decimal position = 0m;

//            if (argc > 1)

//            {

//                position = decimal.Parse(args[1]);
//            }



//            // Get the test velocity

//            decimal velocity = 0m;

//            if (argc > 2)

//            {

//                velocity = decimal.Parse(args[2]);

//            }



//            // get the test BSC203 serial number

//            string serialNo = args[0];



//            try

//            {

//                // Tell the device manager to get the list of all devices connected to the computer

//                DeviceManagerCLI.BuildDeviceList();

//            }

//            catch (Exception ex)

//            {

//                // An error occurred - see ex for details

//                Console.WriteLine("Exception raised by BuildDeviceList {0}", ex);

//                Console.ReadKey();

//                return;

//            }



//            // Get available Benchtop Stepper Motor and check our serial number is correct - by using the device prefix

//            // i.e for serial number 70000123, device prefix is 70)

//            List<string> serialNumbers = DeviceManagerCLI.GetDeviceList(BenchtopStepperMotor.DevicePrefix70);

//            if (!serialNumbers.Contains(serialNo))

//            {

//                // The requested serial number is not a BSC203 or is not connected

//                Console.WriteLine("{0} is not a valid serial number", serialNo);

//                Console.ReadKey();

//                return;

//            }



//            // Create the BenchtopStepperMotor device

//            BenchtopStepperMotor device = BenchtopStepperMotor.CreateBenchtopStepperMotor(serialNo);

//            if (device == null)

//            {

//                // An error occured

//                Console.WriteLine("{0} is not a BenchtopStepperMotor", serialNo);

//                Console.ReadKey();

//                return;

//            }



//            // Open a connection to the device.

//            try

//            {

//                Console.WriteLine("Opening device {0}", serialNo);

//                device.Connect(serialNo);

//            }

//            catch (Exception)

//            {

//                // Connection failed

//                Console.WriteLine("Failed to open device {0}", serialNo);

//                Console.ReadKey();

//                return;

//            }



//            // Get the correct channel - channel 1

//            StepperMotorChannel channel = device.GetChannel(1);

//            if (channel == null)

//            {

//                // Connection failed

//                Console.WriteLine("Channel unavailable {0}", serialNo);

//                Console.ReadKey();

//                return;

//            }



//            // Wait for the device settings to initialize - timeout 5000ms

//            if (!channel.IsSettingsInitialized())

//            {

//                try

//                {

//                    channel.WaitForSettingsInitialized(5000);

//                }

//                catch (Exception)

//                {

//                    Console.WriteLine("Settings failed to initialize");

//                }

//            }



//            // Start the device polling

//            // The polling loop requests regular status requests to the motor to ensure the program keeps track of the device.

//            channel.StartPolling(250);

//            // Needs a delay so that the current enabled state can be obtained

//            Thread.Sleep(500);

//            // Enable the channel otherwise any move is ignored 

//            channel.EnableDevice();

//            // Needs a delay to give time for the device to be enabled

//            Thread.Sleep(500);



//            // Call LoadMotorConfiguration on the device to initialize the DeviceUnitConverter object required for real world unit parameters

//            //  - loads configuration information into channel

//            // Use the channel.DeviceID "70xxxxxx-1" to get the channel 1 settings. This is different to the serial number

//            MotorConfiguration motorConfiguration = channel.LoadMotorConfiguration(channel.DeviceID);



//            // Not used directly in example but illustrates how to obtain device settings

//            ThorlabsBenchtopStepperMotorSettings currentDeviceSettings = channel.MotorDeviceSettings as ThorlabsBenchtopStepperMotorSettings;



//            // Display info about device

//            DeviceInfo deviceInfo = channel.GetDeviceInfo();

//            Console.WriteLine("Device {0} = {1}", deviceInfo.SerialNumber, deviceInfo.Name);


//            Home_Method1(channel);

//            // or 

//            //Home_Method2(channel);

//            bool homed = channel.Status.IsHomed;



//            // If a position is requested

//            if (position != 0)

//            {

//                // Update velocity if required using real world methods

//                if (velocity != 0)

//                {

//                    VelocityParameters velPars = channel.GetVelocityParams();

//                    velPars.MaxVelocity = velocity;

//                    channel.SetVelocityParams(velPars);

//                }



//                Move_Method1(channel, position);

//                // or

//                // Move_Method2(channel, position);



//                Decimal newPos = channel.Position;

//                Console.WriteLine("Device Moved to {0}", newPos);

//            }



//            channel.StopPolling();

//            device.Disconnect(true);



//            Console.ReadKey();

//        }



//        public static void Home_Method1(IGenericAdvancedMotor device)

//        {

//            try

//            {

//                Console.WriteLine("Homing device");

//                device.Home(60000);

//            }

//            catch (Exception)

//            {

//                Console.WriteLine("Failed to home device");

//                Console.ReadKey();

//                return;

//            }

//            Console.WriteLine("Device Homed");

//        }



//        public static void Move_Method1(IGenericAdvancedMotor device, decimal position)

//        {

//            try

//            {

//                Console.WriteLine("Moving Device to {0}", position);

//                device.MoveTo(position, 60000);

//            }

//            catch (Exception)

//            {

//                Console.WriteLine("Failed to move to position");

//                Console.ReadKey();

//                return;

//            }

//            Console.WriteLine("Device Moved");

//        }



//        private static bool _taskComplete;

//        private static ulong _taskID;



//        public static void CommandCompleteFunction(ulong taskID)

//        {

//            if ((_taskID > 0) && (_taskID == taskID))

//            {

//                _taskComplete = true;

//            }

//        }



//        public static void Home_Method2(IGenericAdvancedMotor device)

//        {

//            Console.WriteLine("Homing device");

//            _taskComplete = false;

//            _taskID = device.Home(CommandCompleteFunction);

//            while (!_taskComplete)

//            {

//                Thread.Sleep(500);

//                StatusBase status = device.Status;

//                Console.WriteLine("Device Homing {0}", status.Position);



//                // will need some timeout functionality;

//            }

//            Console.WriteLine("Device Homed");

//        }



//        public static void Move_Method2(IGenericAdvancedMotor device, decimal position)

//        {

//            Console.WriteLine("Moving Device to {0}", position);

//            _taskComplete = false;

//            _taskID = device.MoveTo(position, CommandCompleteFunction);

//            while (!_taskComplete)

//            {

//                Thread.Sleep(500);

//                StatusBase status = device.Status;

//                Console.WriteLine("Device Moving {0}", status.Position);



//                // will need some timeout functionality;

//            }

//            Console.WriteLine("Device Moved");

//        }

//    }

//}

