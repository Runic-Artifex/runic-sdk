namespace RunicArtifex.Desktop;

/// <summary>Represents a value returned from a managed binding to JavaScript.</summary>
internal readonly struct WebUiResult
{
    private readonly object? _value;
    private readonly ReadOnlyMemory<byte> _utf8;

    private WebUiResult(WebUiResultKind kind, object? value)
    {
        Kind = kind;
        _value = value;
    }

    private WebUiResult(ReadOnlyMemory<byte> utf8)
    {
        Kind = WebUiResultKind.Utf8;
        _utf8 = utf8;
    }

    /// <summary>Gets a JavaScript null response.</summary>
    public static WebUiResult None { get; } = new(WebUiResultKind.None, null);

    /// <summary>Gets the response value category.</summary>
    public WebUiResultKind Kind { get; }

    /// <summary>Creates an integer response.</summary>
    public static WebUiResult FromInt64(long value) => new(WebUiResultKind.Int64, value);

    /// <summary>Creates a floating-point response.</summary>
    public static WebUiResult FromDouble(double value) => new(WebUiResultKind.Double, value);

    /// <summary>Creates a Boolean response.</summary>
    public static WebUiResult FromBoolean(bool value) => new(WebUiResultKind.Boolean, value);

    /// <summary>Creates a string response.</summary>
    public static WebUiResult FromString(string? value) => new(WebUiResultKind.String, value ?? string.Empty);

    /// <summary>Creates a string response from its UTF-8 bytes, which the page receives as they are.</summary>
    /// <remarks>The bytes are copied into the reply packet; the caller must not change them until the reply was sent.</remarks>
    internal static WebUiResult FromUtf8(ReadOnlyMemory<byte> value) => new(value);

    /// <summary>Creates a string result implicitly.</summary>
    public static implicit operator WebUiResult(string value) => FromString(value);

    /// <summary>Creates an integer result implicitly.</summary>
    public static implicit operator WebUiResult(long value) => FromInt64(value);

    /// <summary>Creates a floating-point result implicitly.</summary>
    public static implicit operator WebUiResult(double value) => FromDouble(value);

    /// <summary>Creates a Boolean result implicitly.</summary>
    public static implicit operator WebUiResult(bool value) => FromBoolean(value);

    internal long Int64Value => _value is long value ? value : default;

    internal double DoubleValue => _value is double value ? value : default;

    internal bool BooleanValue => _value is bool value && value;

    internal string StringValue => _value as string ?? string.Empty;

    internal ReadOnlyMemory<byte> Utf8Value => _utf8;
}

/// <summary>Identifies a managed binding response value category.</summary>
internal enum WebUiResultKind
{
    /// <summary>Returns JavaScript null.</summary>
    None,

    /// <summary>Returns a signed 64-bit integer.</summary>
    Int64,

    /// <summary>Returns an IEEE 754 double.</summary>
    Double,

    /// <summary>Returns a Boolean value.</summary>
    Boolean,

    /// <summary>Returns a string.</summary>
    String,

    /// <summary>Returns a string given as UTF-8 bytes.</summary>
    Utf8,
}
