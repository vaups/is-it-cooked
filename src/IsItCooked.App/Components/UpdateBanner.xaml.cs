// SPDX-License-Identifier: GPL-3.0-or-later
using System.Windows.Controls;
using IsItCooked.Services;

namespace IsItCooked.Components
{
    public partial class UpdateBanner : UserControl
    {
        public UpdateBanner()
        {
            InitializeComponent();
            DataContext = AppState.Current.Updates;
        }
    }
}
