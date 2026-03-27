using BSC_Console_net_managed;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Threading;
using Thorlabs.MotionControl.Benchtop.StepperMotorCLI;
using Thorlabs.MotionControl.DeviceManagerCLI;
using Thorlabs.MotionControl.GenericMotorCLI;
using Thorlabs.MotionControl.GenericMotorCLI.ControlParameters;
using Thorlabs.MotionControl.GenericMotorCLI.AdvancedMotor;
using Thorlabs.MotionControl.GenericMotorCLI.Settings;



namespace IndentTest
{
    internal static class Program
    {
        public static void ApplyDownForce(BSC_Console_net_managed.BenchtopStepperMotorController BenchtopConnection,LoadVue.LoadCellDI1000Connector LoadCellConnection)
        {
            double timeStep = 0.1; //sec
            double timeTotal = 10; //sec
            int totalIterations = (int) Math.Round(timeTotal / timeStep);

            
            BenchtopConnection.MoveTo(1, 5, 4);
            double force= LoadCellConnection.readCell();
            Console.WriteLine(force);
        }


        private static void Main(string[] args)
        {
            string comLV = "COM5"; //Load Vue Com Port
            string serial = "70400554"; //Thorlabs Benchtop Serial Number Found on Back

            using var ctrl = new BSC_Console_net_managed.BenchtopStepperMotorController(serial);

            var connector = new LoadVue.LoadCellDI1000Connector();
            if (connector.Connect(comLV))
            {
                // Now you can send commands

                double val = connector.readCell();
                Console.WriteLine(val);


                ApplyDownForce(ctrl, connector);

                 

                connector.Disconnect();
            }
        }
    }
}
 