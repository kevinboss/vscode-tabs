using Windows.Win32;
using Windows.Win32.Graphics.Direct2D;
using Windows.Win32.Graphics.DirectWrite;
using Windows.Win32.Graphics.Imaging;
using Windows.Win32.System.Com;

namespace VsCodeTabs;

internal static unsafe class Direct2D
{
    static ID2D1Factory* factory;
    static IDWriteFactory* write;
    static IWICImagingFactory* imaging;
    static readonly Lock Gate = new();

    public static ID2D1Factory* Factory
    {
        get
        {
            lock (Gate)
            {
                if (factory is null)
                {
                    var id = ID2D1Factory.IID_Guid;
                    void* created;
                    PInvoke
                        .D2D1CreateFactory(
                            D2D1_FACTORY_TYPE.D2D1_FACTORY_TYPE_MULTI_THREADED,
                            &id,
                            null,
                            &created
                        )
                        .ThrowOnFailure();
                    factory = (ID2D1Factory*)created;
                }
                return factory;
            }
        }
    }

    public static IDWriteFactory* Write
    {
        get
        {
            lock (Gate)
            {
                if (write is null)
                {
                    var id = IDWriteFactory.IID_Guid;
                    void* created;
                    PInvoke
                        .DWriteCreateFactory(
                            DWRITE_FACTORY_TYPE.DWRITE_FACTORY_TYPE_SHARED,
                            &id,
                            &created
                        )
                        .ThrowOnFailure();
                    write = (IDWriteFactory*)created;
                }
                return write;
            }
        }
    }

    public static IWICImagingFactory* Imaging
    {
        get
        {
            lock (Gate)
            {
                if (imaging is null)
                {
                    var clsid = PInvoke.CLSID_WICImagingFactory;
                    var id = IWICImagingFactory.IID_Guid;
                    void* created;
                    PInvoke
                        .CoCreateInstance(&clsid, null, CLSCTX.CLSCTX_INPROC_SERVER, &id, &created)
                        .ThrowOnFailure();
                    imaging = (IWICImagingFactory*)created;
                }
                return imaging;
            }
        }
    }
}
