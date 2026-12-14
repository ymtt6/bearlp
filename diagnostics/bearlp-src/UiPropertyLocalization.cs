using System;
using System.ComponentModel;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Windows.Forms;

namespace bearlp
{
    // Keep original property names, objects and converters: edits still use the native commit/undo path.
    internal static class UiPropertyLocalization
    {
        private static bool initialized;
        internal static void Initialize()
        {
            if (initialized || !UiText.IsEnglish) return;
            initialized = true;
            foreach (Type type in typeof(Program).Assembly.GetTypes())
            {
                if (type.Namespace != "bearlp" || type.ContainsGenericParameters || !type.IsClass || typeof(Control).IsAssignableFrom(type)) continue;
                if (!TypeDescriptor.GetProperties(type).Cast<PropertyDescriptor>().Any(p => HasChinese(p.DisplayName) || HasChinese(p.Category) || HasChinese(p.Description))) continue;
                TypeDescriptor.AddProvider(new Provider(TypeDescriptor.GetProvider(type)), type);
            }
        }

        private static bool HasChinese(string value) { return value != null && value.Any(c => c >= '\u4e00' && c <= '\u9fff'); }

        private sealed class Provider : TypeDescriptionProvider
        {
            internal Provider(TypeDescriptionProvider parent) : base(parent) { }
            public override ICustomTypeDescriptor GetTypeDescriptor(Type objectType, object instance)
            {
                return new Descriptor(base.GetTypeDescriptor(objectType, instance));
            }
        }

        private sealed class Descriptor : CustomTypeDescriptor
        {
            internal Descriptor(ICustomTypeDescriptor parent) : base(parent) { }
            public override PropertyDescriptorCollection GetProperties() { return Wrap(base.GetProperties()); }
            public override PropertyDescriptorCollection GetProperties(Attribute[] attributes) { return Wrap(base.GetProperties(attributes)); }
            private static PropertyDescriptorCollection Wrap(PropertyDescriptorCollection properties)
            {
                return new PropertyDescriptorCollection(properties.Cast<PropertyDescriptor>().Select(p => p is LocalProperty ? p : new LocalProperty(p)).ToArray(), true);
            }
        }

        private sealed class LocalProperty : PropertyDescriptor
        {
            private readonly PropertyDescriptor inner;
            internal LocalProperty(PropertyDescriptor property) : base(property) { inner = property; }
            public override string DisplayName { get { return UiText.Get(inner.DisplayName); } }
            public override string Category { get { return UiText.Get(inner.Category); } }
            public override string Description { get { return UiText.Get(inner.Description); } }
            public override Type ComponentType { get { return inner.ComponentType; } }
            public override Type PropertyType { get { return inner.PropertyType; } }
            public override bool IsReadOnly { get { return inner.IsReadOnly; } }
            public override TypeConverter Converter { get {
                return UiText.IsEnglish && inner.PropertyType.IsEnum && inner.Converter is EnumConverter && Enum.GetNames(inner.PropertyType).Any(HasChinese)
                    ? new LocalEnumConverter(inner.PropertyType) : inner.Converter;
            } }
            public override bool SupportsChangeEvents { get { return inner.SupportsChangeEvents; } }
            public override object GetValue(object component) { return inner.GetValue(component); }
            public override void SetValue(object component, object value) { inner.SetValue(component, value); }
            public override bool CanResetValue(object component) { return inner.CanResetValue(component); }
            public override void ResetValue(object component) { inner.ResetValue(component); }
            public override bool ShouldSerializeValue(object component) { return inner.ShouldSerializeValue(component); }
            public override object GetEditor(Type editorBaseType) { return inner.GetEditor(editorBaseType); }
            public override void AddValueChanged(object component, EventHandler handler) { inner.AddValueChanged(component, handler); }
            public override void RemoveValueChanged(object component, EventHandler handler) { inner.RemoveValueChanged(component, handler); }
        }

        private sealed class LocalEnumConverter : EnumConverter
        {
            private readonly Type enumType;
            internal LocalEnumConverter(Type type) : base(type) { enumType = type; }
            public override object ConvertTo(ITypeDescriptorContext context, CultureInfo culture, object value, Type destinationType)
            {
                object result = base.ConvertTo(context, culture, value, destinationType);
                return destinationType == typeof(string) ? UiText.Get((string)result) : result;
            }
            public override object ConvertFrom(ITypeDescriptorContext context, CultureInfo culture, object value)
            {
                string text = value as string;
                if (text != null)
                    foreach (string name in Enum.GetNames(enumType))
                        if (text == UiText.Get(name)) return Enum.Parse(enumType, name);
                return base.ConvertFrom(context, culture, value);
            }
        }
    }
}
