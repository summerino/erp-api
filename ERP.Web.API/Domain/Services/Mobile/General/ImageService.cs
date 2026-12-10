using ERP.Common;
using ERP.Web.API.Domain.Interfaces.Mobile.General;
using ERP.Web.API.Domain.Models.Mobile.General;

namespace ERP.Web.API.Domain.Services.Mobile.General;

public class ImageService : IImageService
{
    public SaveResult AddImage(ImageModel data)
    {
        var result = new SaveResult(false);
            
        try
        {
            var bytes = Convert.FromBase64String(data.FileByte);

            // Folder and FileName come from the client: keep the result inside wwwroot/upload.
            var uploadRoot = Path.GetFullPath(Path.Combine(Directory.GetCurrentDirectory(), "wwwroot", "upload"));
            string filedir = Path.GetFullPath(Path.Combine(uploadRoot, data.Folder ?? ""));
            var fileName = Path.GetFileName(data.FileName ?? "");
            if (fileName == "" ||
                (filedir != uploadRoot && !filedir.StartsWith(uploadRoot + Path.DirectorySeparatorChar)))
            {
                result.Message = "Lokasi file tidak valid.";
                return result;
            }

            if (!Directory.Exists(filedir))
            { //check if the folder exists;
                Directory.CreateDirectory(filedir);
            }
            // Unique name, so one user cannot overwrite another's image by reusing its folder and file name.
            string file = Path.Combine(filedir, $"{Guid.NewGuid():N}-{fileName}");
            //Debug.WriteLine(file);
            //Debug.WriteLine(File.Exists(file));

            if (bytes.Length > 0)
            {
                using (var stream = new FileStream(file, FileMode.Create))
                {
                    stream.Write(bytes, 0, bytes.Length);
                    stream.Flush();
                }
            }

            result.Success = true;
            result.Data = Path.GetRelativePath(Path.Combine(Directory.GetCurrentDirectory(), "wwwroot"), file).Replace(Path.DirectorySeparatorChar, '/');
            result.Message = "Gambar berhasil disimpan.";
            return result;
        }
        catch (Exception ex)
        {
            result.Message = ex.InnerException?.Message ?? ex.Message;
            return result;
        }
    }
}