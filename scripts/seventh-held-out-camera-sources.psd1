@{
    'beach-haven' = @{
        Size = '1280x720'
        Frames = 120
        StartSeconds = 20
        Rights = 'Public Domain (USGS)'
        SourcePage = 'https://www.usgs.gov/media/videos/beach-haven-nj-flyover'
        Source = 'https://usgs-ocapsv2-public-input-media.s3.us-west-2.amazonaws.com/assets/palladium/production/s3fs-public/atoms/video/BeachHaven.mp4'
        DownloadSHA256 = 'AC9AF4A03238C0DA2740881CE8BC6782F9C93596CE6304D88BDCC6260E66F89A'
        SHA256 = 'F7E8591CA45D031E186FDCC6B8C12B90EAEDE90CFE390A4411B5D8038073DE83'
        VideoFilter = 'fps=30,crop=720:368:0:56,scale=1280:720:flags=lanczos,setsar=1,format=yuv420p'
    }
    'lava-fountain' = @{
        Size = '1280x720'
        Frames = 120
        StartSeconds = 17
        Rights = 'Public Domain (USGS)'
        SourcePage = 'https://www.usgs.gov/media/videos/timelapse-video-episode-16-lava-fountaining'
        Source = 'https://usgs-ocapsv2-public-input-media.s3.us-west-2.amazonaws.com/assets/palladium/production/s3fs-public/media/video/multimediaFile-4356.mp4'
        DownloadSHA256 = '13AE2C2F4BA8D63E0929F4D30E78C23A46B68381BBA90D1F370BB7134EE78E31'
        SHA256 = '29463F09C62856D632101F497579092C813FC4FC3D61EE00B56667452F3A4F71'
        VideoFilter = 'fps=30,scale=1280:720:force_original_aspect_ratio=increase:flags=lanczos,crop=1280:720,setsar=1,format=yuv420p'
    }
    'underwater-sampler' = @{
        Size = '1280x720'
        Frames = 120
        StartSeconds = 6
        Rights = 'Public Domain (USGS)'
        SourcePage = 'https://www.usgs.gov/media/videos/handheld-underwater-suction-sampler'
        Source = 'https://usgs-ocapsv2-public-input-media.s3.us-west-2.amazonaws.com/assets/palladium/production/s3fs-public/media/video/Handheld%20Underwater%20Suction%20Sampler_v2.mp4'
        DownloadSHA256 = '64F0DD9B35C73E9B294B56FBC439BA77AA62D702E0C35259A4D543E0E9445195'
        SHA256 = '330BC4756A54658205A8061060AFCCB2C59BCCBB73826CFA4325135BC0D3152B'
        VideoFilter = 'crop=1408:1062:256:0,fps=30,scale=1280:720:force_original_aspect_ratio=increase:flags=lanczos,crop=1280:720,setsar=1,format=yuv420p'
    }
}
