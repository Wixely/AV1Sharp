@{
    'biocrust' = @{
        Size = '1280x720'
        Frames = 120
        StartSeconds = 64
        Rights = 'Public Domain (USGS)'
        SourcePage = 'https://www.usgs.gov/media/videos/mapping-biocrust-uas-technology-moab-utah'
        Source = 'https://usgs-ocapsv2-public-input-media.s3.us-west-2.amazonaws.com/assets/palladium/production/s3fs-public/media/video/2022%20Moab%20UAS%20Biocrust%20B-Roll.mp4'
        DownloadSHA256 = '224040E65CA2CA497D71C9D319B173D6D01403B3DEF63D08C95110B27471436C'
        SHA256 = '9013EF614D42714E2DF6409FAB5BA8DC6282B771CEE118615FF3FD7F65A88248'
        VideoFilter = 'fps=30,scale=1280:720:force_original_aspect_ratio=increase:flags=lanczos,crop=1280:720,setsar=1,format=yuv420p'
    }
    'coral-coring' = @{
        Size = '1280x720'
        Frames = 120
        StartSeconds = 10
        Rights = 'Public Domain (USGS)'
        SourcePage = 'https://www.usgs.gov/media/videos/coral-coring-usgs-scientists'
        Source = 'https://usgs-ocapsv2-public-input-media.s3.us-west-2.amazonaws.com/assets/palladium/production/s3fs-public/media/video/Coral%20Coring%20Broll.mp4'
        DownloadSHA256 = '7BC3E3EBA8077EBC06B402DD74D18E5E7045F98D58297C358C8B87532E0747A0'
        SHA256 = '022E6A9732B9BBDF69F6EB8F53D9FE827FF5C03C16CDE0C3F9B79F037DACD38F'
        VideoFilter = 'settb=1/30,setpts=N,fps=30,scale=1280:720:force_original_aspect_ratio=increase:flags=lanczos,crop=1280:720,setsar=1,format=yuv420p'
    }
    'yellowstone-lake' = @{
        Size = '1280x720'
        Frames = 120
        StartSeconds = 10
        Rights = 'Public Domain (USGS)'
        SourcePage = 'https://www.usgs.gov/media/videos/time-lapse-yellowstone-lake-2019-2020'
        Source = 'https://usgs-ocapsv2-public-input-media.s3.us-west-2.amazonaws.com/assets/palladium/production/s3fs-public/atoms/video/YS%20Lake%20Timelapse%202019%20to%202020.mp4'
        DownloadSHA256 = '050763209D2ECE2C72CC2BA5A7EC2852EC0222C4AA63F4E03577A1F4792E79C8'
        SHA256 = '865FCC302BD3F8613C7B8C59D4E34E4B87F9517E9AFB9805AE5DBB4782E1FEE3'
        VideoFilter = 'fps=30,scale=1280:720:force_original_aspect_ratio=increase:flags=lanczos,crop=1280:720,setsar=1,format=yuv420p'
    }
}
