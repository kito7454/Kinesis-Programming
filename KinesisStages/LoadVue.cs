using System;
using System.Globalization;
using System.IO.Ports;

namespace LoadVue
{

    public class LoadCellDI1000Connector
    {
        private SerialPort _port;
        private int _connectedBaudRate = 0;
        public bool IsConnected => _port != null && _port.IsOpen;
        public int ConnectedBaudRate => _connectedBaudRate;

        /// <summary>
        /// Attempts to connect to the DI-1000 load cell interface on the specified COM port.
        /// Tries baud rates in order: 9600, 115200, 230400 (all N-8-1, no flow control).
        /// Verifies connection by sending 2 CRs (second response must be "A") and MODEL command.
        /// </summary>
        /// <param name="portName">COM port name, e.g., "COM3"</param>
        /// <returns>True if connection established successfully</returns>
        public bool Connect(string portName)
        {
            int[] baudRates = { 9600, 115200, 230400 };

            foreach (int baudRate in baudRates)
            {
                try
                {
                    _port = new SerialPort(portName, baudRate, Parity.None, 8, StopBits.One)
                    {
                        Handshake = Handshake.None,
                        ReadTimeout = 2000,  // 2 seconds timeout for reads
                        WriteTimeout = 1000  // 1 second timeout for writes
                    };

                    _port.Open();

                    // Send first CR and read response (ignore content, just to wake up)
                    _port.Write("\r");
                    string resp1 = _port.ReadLine().Trim();

                    // Send second CR and verify response is exactly "A"
                    _port.Write("\r");
                    string resp2 = _port.ReadLine().Trim();
                    if (resp2 != "A")
                    {
                        _port.Close();
                        continue;
                    }

                    // Send MODEL command and verify response contains "DI-1000" or "DI-100"
                    _port.Write("MODEL\r");
                    string modelResp = _port.ReadLine().Trim();
                    if (!modelResp.Contains("DI-1000") && !modelResp.Contains("DI-100"))
                    {
                        _port.Close();
                        continue;
                    }

                    // Success!
                    _connectedBaudRate = baudRate;
                    Console.WriteLine($"Connected successfully at {baudRate} baud. Model: {modelResp}");
                    return true;
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"Failed to connect at {baudRate} baud on {portName}: {ex.Message}");
                    if (_port?.IsOpen == true)
                    {
                        _port.Close();
                    }
                    continue;
                }
            }

            Console.WriteLine("Failed to connect at any baud rate.");
            return false;
        }

        /// <summary>
        /// Sends a command to the device (appends CR automatically).
        /// </summary>
        public string SendCommand(string command)
        {
            if (!IsConnected)
                throw new InvalidOperationException("Not connected.");

            try
            {
                _port.Write(command + "\r");
                return _port.ReadLine().Trim();
            }
            catch (Exception ex)
            {
                throw new InvalidOperationException($"Command failed: {ex.Message}");
            }
        }

        public double readCell()
        {
            if (!IsConnected)
                throw new InvalidOperationException("Not connected.");

            try
            {
                _port.Write("w\r");
                string string_val = _port.ReadLine().Trim();
                if (double.TryParse(string_val, NumberStyles.Float, CultureInfo.InvariantCulture, out double safeValue))
                {
                    double safeRounded = Math.Round(safeValue, 7);
                    return safeRounded;
                }
                else
                { throw new InvalidOperationException("Invalid Cell Readout"); }

            }
            catch (Exception ex)
            {
                throw new InvalidOperationException($"Command failed: {ex.Message}");
            }
        }

        /// <summary>
        /// Closes the connection.
        /// </summary>
        public void Disconnect()
        {
            if (_port?.IsOpen == true)
            {
                _port.Close();
            }
            _connectedBaudRate = 0;
        }
    }




    public class Program
    {
        public static void connectExample()
        {
            var connector = new LoadVue.LoadCellDI1000Connector();
            if (connector.Connect("COM5"))
            {
                // Now you can send commands
                //string status = connector.SendCommand("w");
                //Console.WriteLine($"Force: {status}");

                double val = connector.readCell();
                Console.WriteLine(val);

                // ... do more work ...

                connector.Disconnect();
            }
        } //connect example
    }
}