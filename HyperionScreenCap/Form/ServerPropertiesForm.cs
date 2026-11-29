using HyperionScreenCap.Capture;
using HyperionScreenCap.Model;
using log4net;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Windows.Forms;

namespace HyperionScreenCap
{
    public partial class ServerPropertiesForm : Form
    {
        private static readonly ILog LOG = LogManager.GetLogger(typeof(ServerPropertiesForm));

        public HyperionTaskConfiguration TaskConfiguration { get; private set; }
        public bool SaveRequested { get; private set; }
        private HyperionServer _defaultServerConfiguration;
        private ComboBox cbDx11Monitor;

        /// <summary>
        /// Item of the monitor picker. A null device path means "use the indices".
        /// </summary>
        private class MonitorChoice
        {
            public string DevicePath;
            public string Name;
            public MonitorInfo Monitor;
            public string Label;

            public override string ToString()
            {
                return Label;
            }
        }

        public ServerPropertiesForm(HyperionTaskConfiguration taskConfiguration)
        {
            this._defaultServerConfiguration = HyperionServer.BuildUsingDefaultFbsSettings();
            this.TaskConfiguration = taskConfiguration;
            InitializeComponent();
            this.Text = $"{this.Text} - {taskConfiguration.Id}";
            var protocolColumn = (DataGridViewComboBoxColumn) this.dgHyperionAddress.Columns.GetFirstColumn(DataGridViewElementStates.Visible);
            protocolColumn.DataSource = Enum.GetValues(typeof(HyperionServerProtocol));
            protocolColumn.ValueType = typeof(HyperionServerProtocol);
            AddMonitorPicker();
            InitFormFields();
        }

        private void InitFormFields()
        {
            EnableRelevantDxFields(TaskConfiguration.CaptureMethod);

            SelectValueFromComboBox(cbDx11AdapterIndex, TaskConfiguration.Dx11AdapterIndex); // TODO check item list for each combo box
            SelectValueFromComboBox(cbDx11MonitorIndex, TaskConfiguration.Dx11MonitorIndex);
            tbDx11FrameCaptureTimeout.Text = TaskConfiguration.Dx11FrameCaptureTimeout.ToString();
            SelectValueFromComboBox(cbDx11ImageScalingFactor, TaskConfiguration.Dx11ImageScalingFactor);
            tbDx11MaxFps.Text = TaskConfiguration.Dx11MaxFps.ToString();
            SelectValueFromComboBox(cbDx9MonitorIndex, TaskConfiguration.Dx9MonitorIndex);
            tbDx9CaptureWidth.Text = TaskConfiguration.Dx9CaptureWidth.ToString();
            tbDx9CaptureHeight.Text = TaskConfiguration.Dx9CaptureHeight.ToString();
            tbDx9CaptureInterval.Text = TaskConfiguration.Dx9CaptureInterval.ToString();

            var hyperionServersBindingList = new BindingList<HyperionServer>(TaskConfiguration.HyperionServers);
            var hyperionServersDataSource = new BindingSource(hyperionServersBindingList, null);
            dgHyperionAddress.DataSource = hyperionServersDataSource;
        }

        private void AddMonitorPicker()
        {
            var label = new Label
            {
                Text = "Monitor (recommended)",
                Anchor = AnchorStyles.Left,
                AutoSize = true,
                Margin = new Padding(1, 0, 1, 0)
            };
            cbDx11Monitor = new ComboBox
            {
                DropDownStyle = ComboBoxStyle.DropDownList,
                Anchor = AnchorStyles.Left | AnchorStyles.Right,
                Margin = new Padding(4, 4, 4, 4),
                DropDownWidth = 520,
                Name = "cbDx11Monitor"
            };
            tblDx11Values.Controls.Add(label, 0, 5);
            tblDx11Values.Controls.Add(cbDx11Monitor, 1, 5);

            cbDx11Monitor.Items.Add(new MonitorChoice { Label = "(Use adapter and monitor indices)" });
            MonitorChoice selected = (MonitorChoice) cbDx11Monitor.Items[0];
            bool configuredMonitorFound = false;
            try
            {
                foreach ( MonitorInfo monitor in DisplayInfo.EnumerateMonitors() )
                {
                    if ( string.IsNullOrEmpty(monitor.DevicePath) )
                        continue;
                    var choice = new MonitorChoice
                    {
                        DevicePath = monitor.DevicePath,
                        Name = monitor.DisplayName,
                        Monitor = monitor,
                        Label = monitor.DisplayName
                    };
                    cbDx11Monitor.Items.Add(choice);
                    if ( string.Equals(monitor.DevicePath, TaskConfiguration.Dx11MonitorDevicePath, StringComparison.OrdinalIgnoreCase) )
                    {
                        selected = choice;
                        configuredMonitorFound = true;
                    }
                }
            }
            catch ( Exception ex )
            {
                LOG.Error("Failed to list monitors", ex);
            }

            // Keep the configured monitor even if it is currently disconnected
            if ( !string.IsNullOrEmpty(TaskConfiguration.Dx11MonitorDevicePath) && !configuredMonitorFound )
            {
                selected = new MonitorChoice
                {
                    DevicePath = TaskConfiguration.Dx11MonitorDevicePath,
                    Name = TaskConfiguration.Dx11MonitorName,
                    Label = $"{TaskConfiguration.Dx11MonitorName ?? TaskConfiguration.Dx11MonitorDevicePath} (not connected)"
                };
                cbDx11Monitor.Items.Add(selected);
            }

            cbDx11Monitor.SelectedItem = selected;
            cbDx11Monitor.SelectedIndexChanged += cbDx11Monitor_SelectedIndexChanged;
        }

        private MonitorChoice GetSelectedMonitorChoice()
        {
            return cbDx11Monitor?.SelectedItem as MonitorChoice;
        }

        private void cbDx11Monitor_SelectedIndexChanged(object sender, EventArgs e)
        {
            MonitorChoice choice = GetSelectedMonitorChoice();
            if ( choice?.Monitor != null )
            {
                // Keep the indices in sync, they are used as a fallback
                SelectValueFromComboBox(cbDx11AdapterIndex, choice.Monitor.AdapterIndex);
                SelectValueFromComboBox(cbDx11MonitorIndex, choice.Monitor.MonitorIndex);
            }
            UpdateIndexFieldsState();
        }

        /// <summary>
        /// The indices are only editable when no monitor is picked.
        /// </summary>
        private void UpdateIndexFieldsState()
        {
            if ( cbDx11Monitor == null )
                return;
            bool dx11 = rbcmDx11.Checked;
            bool monitorPicked = !string.IsNullOrEmpty(GetSelectedMonitorChoice()?.DevicePath);
            cbDx11Monitor.Enabled = dx11;
            cbDx11AdapterIndex.Enabled = dx11 && !monitorPicked;
            cbDx11MonitorIndex.Enabled = dx11 && !monitorPicked;
        }

        private void SaveFormFields()
        {
            MonitorChoice monitorChoice = GetSelectedMonitorChoice();
            TaskConfiguration.Dx11MonitorDevicePath = monitorChoice?.DevicePath;
            TaskConfiguration.Dx11MonitorName = monitorChoice?.DevicePath == null ? null : monitorChoice.Name;
            TaskConfiguration.CaptureMethod = rbcmDx11.Checked ? CaptureMethod.DX11 : CaptureMethod.DX9;
            TaskConfiguration.Dx11AdapterIndex = int.Parse(cbDx11AdapterIndex.SelectedItem.ToString());
            TaskConfiguration.Dx11MonitorIndex = int.Parse(cbDx11MonitorIndex.SelectedItem.ToString());
            TaskConfiguration.Dx11FrameCaptureTimeout = int.Parse(tbDx11FrameCaptureTimeout.Text);
            TaskConfiguration.Dx11ImageScalingFactor = int.Parse(cbDx11ImageScalingFactor.SelectedItem.ToString());
            TaskConfiguration.Dx11MaxFps = int.Parse(tbDx11MaxFps.Text);
            TaskConfiguration.Dx9MonitorIndex = int.Parse(cbDx9MonitorIndex.SelectedItem.ToString());
            TaskConfiguration.Dx9CaptureWidth = int.Parse(tbDx9CaptureWidth.Text);
            TaskConfiguration.Dx9CaptureHeight = int.Parse(tbDx9CaptureHeight.Text);
            TaskConfiguration.Dx9CaptureInterval = int.Parse(tbDx9CaptureInterval.Text);
        }

        private void EnableRelevantDxFields(CaptureMethod captureMethod)
        {
            switch(captureMethod)
            {
                case CaptureMethod.DX11:
                    rbcmDx11.Checked = true;
                    cbDx9MonitorIndex.Enabled = false;
                    tbDx9CaptureWidth.Enabled = false;
                    tbDx9CaptureHeight.Enabled = false;
                    tbDx9CaptureInterval.Enabled = false;
                    cbDx11AdapterIndex.Enabled = true;
                    cbDx11MonitorIndex.Enabled = true;
                    tbDx11FrameCaptureTimeout.Enabled = true;
                    cbDx11ImageScalingFactor.Enabled = true;
                    tbDx11MaxFps.Enabled = true;
                    break;

                case CaptureMethod.DX9:
                    rbcmDx9.Checked = true;
                    cbDx11AdapterIndex.Enabled = false;
                    cbDx11MonitorIndex.Enabled = false;
                    tbDx11FrameCaptureTimeout.Enabled = false;
                    cbDx11ImageScalingFactor.Enabled = false;
                    tbDx11MaxFps.Enabled = false;
                    cbDx9MonitorIndex.Enabled = true;
                    tbDx9CaptureWidth.Enabled = true;
                    tbDx9CaptureHeight.Enabled = true;
                    tbDx9CaptureInterval.Enabled = true;
                    break;

                default:
                    throw new NotImplementedException($"The capture method {captureMethod} is not supported");
            }
            UpdateIndexFieldsState();
        }

        private static void SelectValueFromComboBox(ComboBox comboBox, Object value)
        {
            var valueAsString = value.ToString();
            int indexToSelect = 0;
            foreach ( object obj in comboBox.Items )
            {
                if ( obj.Equals(valueAsString) )
                {
                    comboBox.SelectedIndex = indexToSelect;
                    return;
                }
                indexToSelect++;
            }
            LOG.Error($"Unable to select value {value} from comboBox {comboBox.Name}");
        }

        private void btnCancel_Click(object sender, EventArgs e)
        {
            Close();
        }

        private void btnSave_Click(object sender, EventArgs e)
        {
            bool validServerFound = false;
            bool invalidPriority = false;
            // Validate server rows using IP address default value
            for ( int i = 0; i < TaskConfiguration.HyperionServers.Count; i++ )
            {
                HyperionServer server = TaskConfiguration.HyperionServers[i];
                if (server.Priority < HyperionServer.MIN_PRIORITY || server.Priority > HyperionServer.MAX_PRIORITY)
                {
                    invalidPriority = true;
                }
                if ( !_defaultServerConfiguration.Host.Equals(server.Host) )
                {
                    validServerFound = true;
                    break;
                }
            }
            // Check if all rows are invalid
            if ( !validServerFound )
            {
                MessageBox.Show("All Hyperion server host names are invalid. Please sepcify a valid Hyperion server configuraion.");
                return;
            }
            if (invalidPriority)
            {
                MessageBox.Show("Invalid priority value found. Priority should be set within the range 100-199.");
                return;
            }

            TaskConfiguration.HyperionServers.RemoveAll(server => _defaultServerConfiguration.Host.Equals(server.Host));
            SaveRequested = true;
            Close();
        }

        public new void Close()
        {
            SaveFormFields();
            base.Close();
        }

        private void ServerPropertiesForm_Shown(object sender, EventArgs e)
        {
            SaveRequested = false;
        }

        private void dgHyperionAddress_EditingControlShowing(object sender, DataGridViewEditingControlShowingEventArgs e)
        {
            e.Control.KeyPress -= new KeyPressEventHandler(PreventNonNumeric_KeyPressEventHandler);
            if ( dgHyperionAddress.CurrentCell.ColumnIndex == dgHyperionAddress.Columns["clmnPort"].Index
                || dgHyperionAddress.CurrentCell.ColumnIndex == dgHyperionAddress.Columns["clmnPriority"].Index
                || dgHyperionAddress.CurrentCell.ColumnIndex == dgHyperionAddress.Columns["clmnMessageDuration"].Index)
            {
                e.Control.KeyPress += new KeyPressEventHandler(PreventNonNumeric_KeyPressEventHandler);
            }
        }

        private void dgHyperionAddress_CellValueChanged(object sender, DataGridViewCellEventArgs e)
        {
            if (e.RowIndex >= 0 && e.ColumnIndex == dgHyperionAddress.Columns["clmnProtocol"].Index)
            {
                var columnValue = dgHyperionAddress.Rows[e.RowIndex].Cells[e.ColumnIndex].Value;
                if (columnValue != null)
                {
                    var serverProtocol = (HyperionServerProtocol) columnValue;
                    int newPortValue = -1;
                    switch (serverProtocol)
                    {
                        case HyperionServerProtocol.FLAT_BUFFERS:
                            newPortValue = HyperionServer.BuildUsingDefaultFbsSettings().Port;
                            break;

                        case HyperionServerProtocol.PROTOCOL_BUFFERS:
                            newPortValue = HyperionServer.BuildUsingDefaultProtoSettings().Port;
                            break;

                        default:
                            throw new NotImplementedException($"Hyperion server protocol {serverProtocol} is not supported yet");
                    }
                    dgHyperionAddress.Rows[e.RowIndex].Cells["clmnPort"].Value = newPortValue; // Change port according to protocol
                }
            }
        }

        private void PreventNonNumeric_KeyPressEventHandler(object sender, KeyPressEventArgs e)
        {
            if ( !char.IsControl(e.KeyChar) && !char.IsDigit(e.KeyChar) )
            {
                e.Handled = true;
            }
        }

        private void dgHyperionAddress_DefaultValuesNeeded(object sender, DataGridViewRowEventArgs e)
        {
            e.Row.Cells[0].Value = _defaultServerConfiguration.Protocol;
            e.Row.Cells[1].Value = _defaultServerConfiguration.Host;
            e.Row.Cells[2].Value = _defaultServerConfiguration.Port;
            e.Row.Cells[3].Value = _defaultServerConfiguration.Priority;
            e.Row.Cells[4].Value = _defaultServerConfiguration.MessageDuration;
        }

        private void rbcmDx11_CheckedChanged(object sender, EventArgs e)
        {
            if ( rbcmDx11.Checked )
                EnableRelevantDxFields(CaptureMethod.DX11);
            else
                EnableRelevantDxFields(CaptureMethod.DX9);
        }
    }
}
