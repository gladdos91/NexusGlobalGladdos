using NGController.Models;
using NGController.Services;
using System;
using System.Globalization;
using System.Windows.Data;

namespace NGController.Views.Converters
{
    /// <summary>Shows a server ID as its cluster, sector and server name.</summary>
    public class ServerPlaceConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            return value is byte serverID ? ServerPlace.Describe(ControllerConfigService.Current, serverID) : "";
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        {
            throw new NotImplementedException();
        }
    }
}
